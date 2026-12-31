using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.Tests.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// #5873 — a prevention shield whose rider deals damage. The rider's damage is a new event
/// (CR 615.5: "the rest of the effect takes place immediately afterward"), offered to the bus again while the
/// shield's own <c>Replace</c> is still running. A one-shot effect is used up when it applies (CR 614.5), so the
/// shield no longer sees what it caused. Before the fix, Palm then a Bolt at its own controller recursed until the
/// process died of a stack overflow.
/// </summary>
public class DeflectingPalmReentryTests : IDisposable
{
    private readonly TestGame _game = new(carol: new());
    private Player Alice => _game.Alice;
    private Player Bob => _game.Bob;
    private Player Carol => _game.Carol;
    private ReplacementBus Bus => _game.Services.Replacements;

    public DeflectingPalmReentryTests() => Bus.RegisterSuppressor(new DamageRecursionGuard());

    public void Dispose() => _game.Dispose();

    // The shield on its own, taking any source: these tests are about the shield meeting its own rider, and a
    // source chosen as Palm resolves (CR 609.7) has its game in HandBuiltLinesInAGameTests.
    private Card Shield(Player caster, string name = "Deflecting Palm", bool gainLife = false)
    {
        var card = (Card)_game.Place(caster, name, ZoneType.Graveyard);
        Bus.Register(new PreventNextDamageFromChosenSourceShield(caster, source: card)
        {
            Aftermath = gainLife ? new PreventionAftermath.GainLife() : new PreventionAftermath.ReturnDamage(card),
        });
        return card;
    }

    private Task<Card> PalmAsync(Player caster)
    {
        _game.SetTurn(caster);
        return Task.FromResult(Shield(caster));
    }

    private async Task BoltAsync(Player caster, Player target)
    {
        _game.SetTurn(caster);
        var bolt = _game.Place(caster, "Lightning Bolt", ZoneType.Hand);
        _game.AddMana(caster, "R");
        (await _game.CastAsync(caster, bolt, target)).Should().BeTrue();
        await _game.ResolveAsync();
    }

    private int Shields => Bus.Registered<DamageIntent>().OfType<PreventNextDamageFromChosenSourceShield>().Count();

    // CR 614.5, 615.5. The crash: the shield was still registered while its rider dealt damage to the same player.
    [Fact]
    public async Task PalmThenBoltYourself_PreventsOnce_AndTheRiderIsANewEventTheShieldDoesNotSee()
    {
        var palm = await PalmAsync(Alice);
        Shields.Should().Be(1);
        var dealt = _game.Record<DamageDealtEvent>();

        await BoltAsync(Alice, Alice);

        Alice.LifeTotal.Should().Be(17, "the Bolt's 3 is prevented and the Palm deals 3 to Alice as a new event");
        var hit = dealt.Should().ContainSingle().Subject;
        hit.TargetPlayer.Should().BeSameAs(Alice);
        hit.Amount.Should().Be(3);
        hit.SourceCard.Should().BeSameAs(palm, "the rider's damage is dealt by Deflecting Palm, not by the Bolt (#3991)");
        Shields.Should().Be(0, "the shield is used up");
        await BoltAsync(Alice, Alice);
        Alice.LifeTotal.Should().Be(14, "the next Bolt is not prevented: Palm says the next time");
    }

    [Fact]
    public async Task ReturnDamageGoesToTheResolvingCopyControllerOnce()
    {
        await PalmAsync(Alice);
        var bolt = _game.Place(Bob, "Lightning Bolt", ZoneType.Stack);
        using var scope = DamageSourceScope.Enter(new Majik.Core.Spells.Spell(bolt, Carol));

        DamageFunnel.Deal(Alice, 3, bolt, bus: Bus).Should().Be(0);
        (Alice.LifeTotal, Bob.LifeTotal, Carol.LifeTotal).Should().Be((20, 20, 17));
    }

    [Fact]
    public void ADirectShieldCallbackReceivesOnlyTheAmountItPrevented()
    {
        var callback = new List<int>();
        Bus.Register(new PreventNextDamageFromChosenSourceShield(Alice, (amount, _) => callback.Add(amount)));

        Bus.Apply(new DamageIntent(Bob, 4, TargetPlayer: Carol))!.Amount.Should().Be(4);
        Bus.Apply(new DamageIntent(Bob, 3, TargetPlayer: Alice)).Should().BeNull();
        Bus.Apply(new DamageIntent(Bob, 2, TargetPlayer: Alice))!.Amount.Should().Be(2);
        callback.Should().Equal(3);
    }

    // CR 615.5, 614.5. Two shields: the second prevents the first one's rider damage, then deals its own.
    [Fact]
    public async Task TwoPalms_EachPreventsOnce_TheSecondPreventsTheFirstOnesRider()
    {
        var first = await PalmAsync(Alice);
        var second = await PalmAsync(Alice);
        Shields.Should().Be(2);
        var dealt = _game.Record<DamageDealtEvent>();

        await BoltAsync(Alice, Alice);

        Alice.LifeTotal.Should().Be(17);
        Shields.Should().Be(0, "both are used up: the Bolt's damage and the first rider's damage were each prevented once");
        var hit = dealt.Should().ContainSingle("the first rider's damage was prevented").Subject;
        hit.SourceCard.Should().BeSameAs(second, "what reached Alice is the second Palm's rider");
        first.Should().NotBeSameAs(second);
    }

    // CR 615.5, 614.5. Palm against Palm: each rider is prevented by the other player's shield, then it ends.
    [Fact]
    public async Task PalmAgainstPalm_BothShieldsAreUsedAndTheGameGoesOn()
    {
        var alicePalm = await PalmAsync(Alice);
        var bobPalm = await PalmAsync(Bob);
        var dealt = _game.Record<DamageDealtEvent>();

        await BoltAsync(Bob, Alice);

        Alice.LifeTotal.Should().Be(17, "Alice's Palm prevented the Bolt; Bob's Palm prevented that rider; Palm B dealt 3 to Alice");
        Bob.LifeTotal.Should().Be(20);
        Shields.Should().Be(0);
        var hit = dealt.Should().ContainSingle().Subject;
        hit.SourceCard.Should().BeSameAs(bobPalm);
        hit.TargetPlayer.Should().BeSameAs(Alice);
        alicePalm.Should().NotBeNull();
        await _game.BeginStepAsync(Majik.Core.StateMachine.StepStateType.End);
    }

    // CR 614.9, 614.5, 615.5. A one-shot redirection of damage to Bob onto Alice: the same event, then prevented.
    [Fact]
    public async Task APalmAgainstAOneShotRedirection_ThePreventedDamageWasRedirectedFirst()
    {
        await PalmAsync(Alice);
        Bus.Register(new LambdaReplacement<DamageIntent>(
            (intent, _) => ReferenceEquals(intent.TargetPlayer, Bob),
            (intent, _) => intent with { TargetPlayer = Alice },
            oneShot: true, tag: "redirect to Alice"));

        await BoltAsync(Alice, Bob);

        Alice.LifeTotal.Should().Be(17, "redirected to Alice, prevented by her Palm, then Palm deals 3 to the Bolt's controller (Alice)");
        Bob.LifeTotal.Should().Be(20);
        Shields.Should().Be(0);
        Bus.Registered<DamageIntent>().Should().BeEmpty("both one-shot effects are used up");
    }

    // CR 614.5 is per event: a static redirection sees the rider's damage as a new event and redirects it again.
    [Fact]
    public async Task AStaticRedirection_SeesTheRidersDamageAsANewEvent_AndRedirectsItBackToTheOriginalTarget()
    {
        await PalmAsync(Alice);
        Bus.Register(new LambdaReplacement<DamageIntent>(
            (intent, _) => ReferenceEquals(intent.TargetPlayer, Bob),
            (intent, _) => intent with { TargetPlayer = Alice }, tag: "static redirect"));
        var dealt = _game.Record<DamageDealtEvent>();

        await BoltAsync(Bob, Bob);

        // The Bolt (to Bob) is redirected to Alice and prevented; the rider deals 3 to Bob, which is redirected to Alice again.
        Alice.LifeTotal.Should().Be(17);
        Bob.LifeTotal.Should().Be(20);
        dealt.Should().ContainSingle().Which.TargetPlayer.Should().BeSameAs(Alice);
        Bus.Registered<DamageIntent>().Should().ContainSingle("the static redirection stays; the shield is used up");
    }

    // CR 614.5, 615.5. Three seats: the rider crosses to a third seat's shield and ends there.
    [Fact]
    public async Task ThreeSeats_AlicesRiderIsPreventedByCarolsPalm_AndCarolsRiderLandsOnAlice()
    {
        await PalmAsync(Alice);
        await PalmAsync(Carol);

        await BoltAsync(Carol, Alice);

        Alice.LifeTotal.Should().Be(17, "Alice's Palm prevented the Bolt and dealt 3 to Carol; Carol's Palm prevented that and dealt 3 to Alice");
        Carol.LifeTotal.Should().Be(20);
        Bob.LifeTotal.Should().Be(20);
        Shields.Should().Be(0);
    }

    [Fact]
    public async Task ThreeSeats_ASeatNotInvolvedKeepsItsShield()
    {
        await PalmAsync(Alice);
        await PalmAsync(Carol);

        await BoltAsync(Bob, Alice);

        Alice.LifeTotal.Should().Be(20, "prevented");
        Bob.LifeTotal.Should().Be(17, "Alice's Palm dealt 3 to the Bolt's controller");
        Carol.LifeTotal.Should().Be(20);
        Shields.Should().Be(1, "Carol's shield was not used");
        Bus.Registered<DamageIntent>().OfType<PreventNextDamageFromChosenSourceShield>().Single().Beneficiary
            .Should().BeSameAs(Carol);
    }

    // CR 608.2h, 800.4a. The prevented source's controller left the game: its damage is prevented, the rider has no one to hit.
    [Fact]
    public async Task TheSourcesControllerHasLeftTheGame_TheDamageIsPrevented_AndTheRiderDealsNothing()
    {
        await PalmAsync(Alice);
        var creature = _game.Place(Bob, "Grizzly Bears");
        using (_game.Game.EnterScope()) _game.Game.Leave(Bob, LeaveReason.Conceded);
        var dealt = _game.Record<DamageDealtEvent>();

        using (_game.Game.EnterScope()) DamageFunnel.Deal(Alice, 3, creature).Should().Be(0);

        Alice.LifeTotal.Should().Be(20);
        dealt.Should().BeEmpty();
        Shields.Should().Be(0, "the shield was used up by the prevention");
    }

    // CR 800.4a, three seats. The Palm's own controller left the game: no damage can be dealt to her, so the shield
    // never applies and deals nothing, and the others' game goes on.
    [Fact]
    public async Task ThePalmsControllerHasLeftTheGame_TheShieldDoesNothing_AndTheOthersPlayOn()
    {
        await PalmAsync(Alice);
        var creature = _game.Place(Bob, "Grizzly Bears");
        using (_game.Game.EnterScope()) _game.Game.Leave(Alice, LeaveReason.Conceded);
        var dealt = _game.Record<DamageDealtEvent>();

        using (_game.Game.EnterScope()) DamageFunnel.Deal(Alice, 3, creature).Should().Be(0);
        await BoltAsync(Bob, Carol);

        Carol.LifeTotal.Should().Be(17);
        Bob.LifeTotal.Should().Be(20, "no rider ran");
        dealt.Should().ContainSingle().Which.TargetPlayer.Should().BeSameAs(Carol);
    }

    // CR 608.2h, 113.7a. A source that has left the battlefield: what it was and who controlled it is last known information.
    [Fact]
    public async Task TheSourceLeftTheBattlefield_TheRiderStillHitsItsLastKnownController()
    {
        await PalmAsync(Alice);
        _game.SetTurn(Bob);
        var fanatic = (Creature)_game.Place(Bob, "Mogg Fanatic");
        var ability = fanatic.Abilities.OfType<ActivatedAbility>()
            .Single(a => a.Costs.OfType<AdditionalCost>().Any(c => c.CostType == AdditionalCostType.Sacrifice));

        (await _game.ActivateAsync(Bob, ability, Alice)).Should().BeTrue();
        fanatic.Zone.Should().Be(ZoneType.Graveyard, "it was sacrificed as a cost");
        await _game.ResolveAsync();

        Alice.LifeTotal.Should().Be(20, "the 1 damage was prevented");
        Bob.LifeTotal.Should().Be(19, "Palm dealt 1 to the controller the Fanatic had when it left");
        Shields.Should().Be(0);
    }

    // The bot's simulation: a copy of the game carries the shield and its Bolt-yourself ends there. The live game is untouched.
    [Fact]
    public async Task ASimulationCopy_PreventsOnce_AndTheLiveGameKeepsItsShieldAndItsBolt()
    {
        await PalmAsync(Alice);
        var bolt = _game.Place(Alice, "Lightning Bolt", ZoneType.Hand);
        _game.AddMana(Alice, "R");
        (await _game.CastAsync(Alice, bolt, Alice)).Should().BeTrue("the Bolt is on the stack, the shield is waiting");
        Shields.Should().Be(1);

        using var copy = new GameCopy(_game);
        copy.Services.Replacements.Registered<DamageIntent>().OfType<PreventNextDamageFromChosenSourceShield>()
            .Should().ContainSingle("the copy carries the shield");
        await copy.ResolveAsync();

        copy.Of(Alice).LifeTotal.Should().Be(17, "prevented once in the copy, the rider's damage is a new event");
        copy.Services.Replacements.Registered<DamageIntent>().Should().BeEmpty();
        Alice.LifeTotal.Should().Be(20, "the live game saw nothing");
        Shields.Should().Be(1);

        await _game.ResolveAsync();
        Alice.LifeTotal.Should().Be(17, "the live game resolves the same Bolt the same way");
        Shields.Should().Be(0);
    }

    // A fork taken from inside the rider's own damage: the shield is already used up, so the fork carries none.
    // It holds the record of it that a payment may take back (CR 734.1), and runs none of the live replacements.
    [Fact]
    public async Task AForkTakenWhileTheRiderIsBeingDealt_CarriesNoShield_AndTheLiveGameFinishes()
    {
        var depth = typeof(Majik.Core.Effects.ReplacementBus).GetField("_replacing", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        await PalmAsync(Alice);
        ClonedGame? fork = null;
        object? running = null;
        Shields.Should().Be(1);
        var shield = _game.Services.Replacements.Registered<DamageIntent>().Single();
        _game.Services.Replacements.UsedSince = [];
        _game.Services.EventBus.Subscribe<DamageDealtEvent>(_ =>
        {
            running ??= depth.GetValue(_game.Services.Replacements);
            fork ??= GameStateCloner.Clone(_game.Players);
        });

        // Damage dealt by itself, not by a resolving spell, so the rider's damage is announced inside the
        // shield's Replace; a definition's damage event is announced after it.
        var source = _game.Place(Alice, "Grizzly Bears");
        using (_game.Game.EnterScope()) DamageFunnel.Deal(Alice, 3, source);

        Alice.LifeTotal.Should().Be(17);
        fork.Should().NotBeNull("the rider's damage was announced");
        fork!.Players[0].Game!.Services.Replacements.Registered<DamageIntent>()
            .Should().BeEmpty("the shield was used up before the fork was taken");
        running.Should().Be(1, "the fork was taken inside the shield's Replace");
        var bus = fork.Players[0].Game!.Services.Replacements;
        depth.GetValue(bus).Should().Be(0);
        bus.UsedSince.Should().ContainSingle().Which.Effect.Should().BeOfType(shield.GetType()).And.NotBeSameAs(shield);
        fork.Players[0].LifeTotal.Should().Be(17);
    }

    // A copy of the game resolving Palm registers the shield on its own bus (the resolving game's), not on the live bus.
    [Fact]
    public async Task APalmResolvingInACopy_RegistersOnTheCopysBus_AndPreventsThereOnce()
    {
        using var copy = new GameCopy(_game);
        var palm = copy.Place(Alice, "Deflecting Palm", ZoneType.Hand);
        var bolt = copy.Place(Alice, "Lightning Bolt", ZoneType.Hand);
        var before = Bus.Count;
        using (copy.Game.EnterScope())
        {
            StartingMana.AddManaToPool(copy.Of(Alice), Majik.Core.ValueObjects.ManaCost.Parse("RWR"));
        }
        copy.Script(Alice).QueueTargets([copy.Of(Alice)]);

        // The Bolt first: Palm chooses a source that exists as it resolves (CR 609.7).
        (await copy.ActAsync(Alice, new PriorityAction.CastSpell(bolt, []))).Should().BeTrue();
        (await copy.ActAsync(Alice, new PriorityAction.CastSpell(palm, []))).Should().BeTrue();
        await copy.ResolveAsync();
        Bus.Count.Should().Be(before, "the live bus is unchanged");
        copy.Of(Alice).LifeTotal.Should().Be(17);
        copy.Services.Replacements.Registered<DamageIntent>().Should().BeEmpty();
        Alice.LifeTotal.Should().Be(20);
    }

    // The source Palm named and the spell it was are the copy's own objects (CR 609.7a, 615.5).
    [Fact]
    public async Task AWaitingPalmIsCopiedWithItsChosenSource()
    {
        var giant = _game.Place(Bob, "Hill Giant");
        var palm = _game.Place(Alice, "Deflecting Palm", ZoneType.Hand);
        _game.AddMana(Alice, "RW");
        _game.Script(Alice).QueueFromPile(giant);
        (await _game.CastAsync(Alice, palm)).Should().BeTrue();
        await _game.ResolveAsync();

        using (var copy = new GameCopy(_game))
        {
            var shield = copy.Services.Replacements.Registered<DamageIntent>()
                .OfType<PreventNextDamageFromChosenSourceShield>().Should().ContainSingle().Subject;
            var theirs = copy.Of(Bob).Zones.Battlefield.GetCards().Single();
            shield.Chosen!.Card.Should().BeSameAs(theirs).And.NotBeSameAs(giant);
            shield.Aftermath.Should().BeOfType<PreventionAftermath.ReturnDamage>().Which.RememberedSource!.Controller
                .Should().BeSameAs(copy.Of(Alice));
            using var scope = copy.Game.EnterScope();
            DamageFunnel.Deal(copy.Of(Alice), 3, theirs).Should().Be(0);
            (copy.Of(Alice).LifeTotal, copy.Of(Bob).LifeTotal).Should().Be((20, 17));
        }

        (Alice.LifeTotal, Bob.LifeTotal, Shields).Should().Be((20, 20, 1));
    }

    // Resolve a spell already on the live stack, not a card newly built inside the copy.
    [Fact]
    public async Task AShieldSpellOnTheStackResolvesOnlyInTheCopy()
    {
        var reverse = _game.Place(Alice, "Reverse Damage", ZoneType.Hand);
        _game.Place(Bob, "Grizzly Bears");
        _game.AddMana(Alice, "1WW");
        (await _game.CastAsync(Alice, reverse)).Should().BeTrue();
        using var copy = new GameCopy(_game);
        await copy.ResolveAsync();
        var shield = copy.Services.Replacements.Registered<DamageIntent>()
            .OfType<PreventNextDamageFromChosenSourceShield>().Should().ContainSingle().Subject;
        shield.Beneficiary.Should().BeSameAs(copy.Of(Alice));
        DamageFunnel.Deal(copy.Of(Alice), 2, copy.Of(Bob).Zones.Battlefield.GetCards().Single()).Should().Be(0);
        copy.Of(Alice).LifeTotal.Should().Be(22);
        Alice.LifeTotal.Should().Be(20);
        Shields.Should().Be(0);
    }

    // CR 616.1, 614.5. Two shields apply to one event: the player's pick is the one used up, the other stays.
    [Theory]
    [InlineData("Deflecting Palm")]
    [InlineData("Reverse Damage")]
    public async Task TwoDifferentShields_OnlyTheChosenOneIsUsedUp(string chosen)
    {
        await PalmAsync(Alice);
        _game.SetTurn(Alice);
        Shield(Alice, "Reverse Damage", gainLife: true);
        Shields.Should().Be(2);
        // The orders are offered in the order the shields were made.
        var pick = chosen == "Deflecting Palm" ? 0 : 1;
        _game.Script(Alice).QueueReplacementOrder(pick);

        await BoltAsync(Bob, Alice);

        var offered = _game.Script(Alice).ReplacementOrdersAsked.Should()
            .ContainSingle("Alice orders the two shields").Subject;
        offered[pick].Should().Contain(chosen);
        var left = Bus.Registered<DamageIntent>().OfType<PreventNextDamageFromChosenSourceShield>().Single();
        if (chosen == "Deflecting Palm")
        {
            (Alice.LifeTotal, Bob.LifeTotal).Should().Be((20, 17));
            left.Source!.Name.Should().Be("Reverse Damage");
        }
        else
        {
            (Alice.LifeTotal, Bob.LifeTotal).Should().Be((23, 20));
            left.Source!.Name.Should().Be("Deflecting Palm");
        }
    }

    // ── The class: every prevention whose rider deals damage ───────────────────────────────────────────────

    [Fact]
    public async Task ReverseDamage_ThenBoltYourself_PreventsOnce_AndGainsTheLifeOnce()
    {
        _game.SetTurn(Alice);
        Shield(Alice, "Reverse Damage", gainLife: true);
        Shields.Should().Be(1);

        await BoltAsync(Alice, Alice);

        Alice.LifeTotal.Should().Be(23, "the Bolt's 3 is prevented and she gains 3 (CR 615.5)");
        Shields.Should().Be(0);
    }

    // Test-only immediate riders (CR 615.5). A "when" trigger uses the stack separately (CR 603.12).
    private sealed class Prevention(Func<DamageIntent, bool> applies, Action<int, DamageIntent> rider, bool oneShot)
        : IDamagePrevention, IEndOfTurnExpirable
    {
        public int Prevented { get; private set; }
        public bool OneShot => oneShot;
        public object? Tag => this;
        public bool ExpiresAtEndOfTurn => true;
        public bool Applies(DamageIntent intent, IReadOnlyList<object> history) => intent.Amount > 0 && applies(intent);
        public DamageIntent? Preview(DamageIntent intent, IReadOnlyList<object> history) => null;
        public DamageIntent? Replace(DamageIntent intent, IReadOnlyList<object> history)
        {
            Prevented += intent.Amount;
            rider(intent.Amount, intent);
            return null;
        }
    }

    // A next-instance shield with a rider (CR 615.8). A next-N shield instead retains unused points (CR 615.7).
    [Fact]
    public async Task AOneShotPreventionWhoseRiderHitsItsOwnBeneficiary_IsUsedUpFirst()
    {
        var shield = new Prevention(i => ReferenceEquals(i.TargetPlayer, Alice),
            (amount, _) => DamageFunnel.Deal(Alice, amount, Bob), oneShot: true);
        Bus.Register(shield);

        await BoltAsync(Bob, Alice);

        Alice.LifeTotal.Should().Be(17, "prevented once; the rider's damage is a new event the used-up shield does not see");
        shield.Prevented.Should().Be(3);
        Bus.Registered<DamageIntent>().Should().BeEmpty();
    }

    // CR 615.5, 615.7. A next-N rider (e.g. Vengeful Archon) spends points before dealing damage.
    // Its own damage can use the remaining points. Only the next-instance family is OneShot.
    private sealed class PointRider(Player beneficiary, object source, int points = 3, int? oneRider = null) : IDamagePrevention
    {
        private readonly PreventNextNDamageToAnyTargetShield _pool = new(points);
        public bool OneShot => false;
        public object? Tag => this;
        public int Remaining => _pool.RemainingPool;
        public bool Applies(DamageIntent intent, IReadOnlyList<object> history) =>
            intent.TargetPlayer == beneficiary && _pool.Applies(intent, history);
        public DamageIntent? Preview(DamageIntent intent, IReadOnlyList<object> history) => _pool.Preview(intent, history);
        public DamageIntent? Replace(DamageIntent intent, IReadOnlyList<object> history)
        {
            var result = _pool.Replace(intent, history);
            if (oneRider is null)
                DamageFunnel.Deal(beneficiary, intent.Amount - (result?.Amount ?? 0), source);
            else if (!ReferenceEquals(intent.Source, source))
                DamageFunnel.Deal(beneficiary, oneRider.Value, source);
            return result;
        }
    }

    [Fact]
    public void APointRiderCanPreventItsOwnDamageUntilThePoolIsSpent()
    {
        var shield = new PointRider(Alice, Alice);
        Bus.Register(shield);
        using var scope = _game.Game.EnterScope();
        DamageFunnel.Deal(Alice, 1, Bob).Should().Be(0);
        shield.Remaining.Should().Be(0);
        Alice.LifeTotal.Should().Be(19);
        DamageFunnel.Deal(Alice, 2, Bob).Should().Be(2);
    }

    [Theory]
    [InlineData(4, 19, 0)]
    [InlineData(6, 20, 1)]
    public async Task APointRiderCanUseOnlyTheUnreservedPoints(int points, int life, int remaining)
    {
        var shield = new PointRider(Alice, Alice, points, oneRider: 2);
        Bus.Register(shield);

        await BoltAsync(Bob, Alice);

        Alice.LifeTotal.Should().Be(life);
        shield.Remaining.Should().Be(remaining);
    }

    // CR 615.7, 616.1. While Carol orders her replacements, the shield's two points are reserved for Bob in this game only: a copy
    // of the game (what a bot searches in) has its own shield, which nothing has used, and a second game knows of none.
    [Fact]
    public async Task ShieldsReservedDuringAQuestionStayReservedInThatGameOnly()
    {
        var shield = new PreventNextNDamageToAnyTargetShield(2);
        Bus.Register(shield);
        Bus.Register(new LambdaReplacement<DamageIntent>((i, _) => i.TargetPlayer == Carol, (i, _) => i with { Amount = i.Amount + 1 }, tag: "add"));
        Bus.Register(new LambdaReplacement<DamageIntent>((i, _) => i.TargetPlayer == Carol, (i, _) => i with { Amount = i.Amount * 2 }, tag: "double"));
        var question = new AskedOrder();
        _game.SetAgent(Carol, question);
        (int Copy, int Pool, int Other, int Same)? during = null;
        question.Asked = () =>
        {
            Bus.PreparingDamage.Should().NotBeNull();
            using var copy = new GameCopy(_game, withStack: false);
            copy.Services.Replacements.PreparingDamage.Should().BeNull();
            var inCopy = DamageFunnel.Deal(copy.Of(Alice), 1, copy.Of(Bob));
            var pool = copy.Services.Replacements.Registered<DamageIntent>().OfType<PreventNextNDamageToAnyTargetShield>().Single().RemainingPool;
            using var second = new TestGame();
            second.Services.Replacements.Register(new PreventNextNDamageToAnyTargetShield(4));
            int inSecond;
            using (second.Game.EnterScope()) inSecond = DamageFunnel.Deal(second.Alice, 3, second.Bob);
            int same;
            using (_game.Game.EnterScope()) same = DamageFunnel.Deal(Alice, 1, Bob);
            during = (inCopy, pool, inSecond, same);
        };
        _game.AddMana(Bob, "RRR");
        _game.SetTurn(Bob);
        (await _game.CastAsync(Bob, _game.Place(Bob, "Steam Blast", ZoneType.Hand))).Should().BeTrue();

        await _game.ResolveAsync();

        during.Should().Be((0, 1, 0, 1));
        // Bob is the active player, so his replacements come first: the shield went to him.
        (Alice.LifeTotal + Bob.LifeTotal).Should().Be(20 + 20 - 1 - 2);
        shield.RemainingPool.Should().Be(0);
        Bus.PreparingDamage.Should().BeNull();
    }

    private sealed class AskedOrder : StubAgent, IPlayerAgent
    {
        internal Action? Asked;

        public Task<PriorityAction> ChoosePriorityActionAsync(GameContext ctx, CancellationToken ct) => Task.FromResult(PriorityAction.Pass);

        public Task<int> ChooseReplacementOrderAsync(GameContext ctx, IReadOnlyList<string> options, CancellationToken ct)
        {
            Asked?.Invoke();
            Asked = null;
            return Task.FromResult(0);
        }
    }

    // Comeuppance's noncreature case. The rider's source is controlled by the protected player.
    [Fact]
    public async Task APreventionThatLastsTheTurn_SeesEachEventOnce_AndItsRiderIsOutsideItsOwnText()
    {
        var spell = (Card)_game.Place(Alice, "Lightning Bolt", ZoneType.Stack);
        var harm = new Prevention(
            i => ReferenceEquals(i.TargetPlayer, Alice) && !ReferenceEquals(DamageSourceInfo.ControllerOf(i.Source), Alice),
            (amount, intent) => DamageFunnel.Deal(intent.SourceController!, amount, spell), oneShot: false);
        Bus.Register(harm);

        await BoltAsync(Bob, Alice);
        await BoltAsync(Carol, Alice);

        Alice.LifeTotal.Should().Be(20);
        Bob.LifeTotal.Should().Be(17);
        Carol.LifeTotal.Should().Be(17);
        harm.Prevented.Should().Be(6);
        Bus.Registered<DamageIntent>().Should().ContainSingle("it lasts the turn");
    }

    // An immediate rider on a creature. Phyrexian Vindicator's actual "when" ability is a separate trigger.
    [Fact]
    public async Task APreventionOnACreature_WhoseRiderHitsAnotherPlayer_EndsThere()
    {
        var creature = (Creature)_game.Place(Alice, "Grizzly Bears");
        var shield = new Prevention(i => ReferenceEquals(i.TargetCreature, creature),
            (amount, _) => DamageFunnel.Deal(Carol, amount, creature), oneShot: false);
        Bus.Register(shield);

        using (_game.Game.EnterScope()) DamageFunnel.Deal(creature, 2, Bob).Should().Be(0);

        creature.Damage.Should().Be(0);
        Carol.LifeTotal.Should().Be(18);
        shield.Prevented.Should().Be(2);
    }
}
