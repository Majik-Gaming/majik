using System.Collections.Immutable;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The independently targeted dealer and recipient of Bite Down (CR 115.1a, 120.7, 120.8, 608.2b).
/// A live animated permanent may fill either target. The dealer keeps its own damage abilities, and neither slot
/// uses a new incarnation or last-known information when its target has become illegal.
/// Hard-Hitting Question and Master's Rebuke share the wording and await their per-card games.</summary>
[CatalogOwner(typeof(CreaturePowerDamageFamily))]
[PlaysFamily(CreaturePowerDamageFamily.FamilyName)]
[Trait("Category", "Guard")]
public sealed partial class CreaturePowerDamageInAGameTests
{
    private const string Family = "line." + CreaturePowerDamageFamily.FamilyName;
    private const string BiteDown = "Bite Down";

    public static readonly IReadOnlyDictionary<string, string> NotYet = ImmutableDictionary<string, string>.Empty;

    public static bool Selects(CardEntity card) => card.Name is BiteDown or RamThrough;

    [Fact]
    [ProvesFamily(Family, Scenario.Baseline, Partition = CreaturePowerDamageFamily.CreatureOrPlaneswalker)]
    public Task Baseline()
    {
        var proof = new CreaturePowerDamageProof();
        return ProofRunner.For(proof).Baseline(Assert.Single(proof.PoolReadings,
            reading => reading.Parameters == CreaturePowerDamageFamily.CreatureOrPlaneswalker));
    }

    [Theory]
    [InlineData("target creature you don't control")]
    [InlineData("target creature or planeswalker you don't control")]
    public void ItsSecondTargetIsTheOneTheSharedPrintedTargetReaderReads(string words)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(BiteDown)!;
        var family = new CreaturePowerDamageFamily();
        var reading = family.Read(row, row.OracleText!);
        Assert.NotNull(reading);
        Assert.Equal(TargetSpec.CreatureOrPlaneswalkerYouDontControl, family.DefineSpell(reading)!.Targets[1]);
        var shared = Grammar.Engine.Start().Read<TargetSpec>(NodeKind.Filter, new Phrase(words));
        Assert.Equal(words, shared!.Description);
    }

    [Theory]
    [InlineData(BiteDown, 2)]
    [InlineData(BiteDown, 4)]
    [InlineData(RamThrough, 2)]
    [InlineData(RamThrough, 4)]
    public async Task CompleteCardEntersAndPlaysInAStrictCommanderGame(string name, int seats)
    {
        Assert.Empty(CardPlayability.RefusedIn([name], EmbeddedCardRepository.Shared, seats));
        const string body = "Rumbling Baloth";
        var seat = new TestSeat(Commanders: ["Ghalta, Primal Hunger"],
            Deck: [name, body, .. Enumerable.Repeat("Forest", 97)]);
        using var game = new TestGame(seat, seat, seats == 4 ? seat : null, dave: seats == 4 ? seat : null,
            format: GameFormat.Commander, playersGame: true);
        var caster = seats == 4 ? game.Carol : game.Alice;
        var dealer = (Permanent)FromLibrary(caster, body, ZoneType.Battlefield);
        var recipient = (Permanent)FromLibrary(game.Bob, body, ZoneType.Battlefield);
        var spell = FromLibrary(caster, name, ZoneType.Hand);
        var hits = game.Record<DamageDealtEvent>();
        game.AddMana(caster, "{1}{G}");
        Assert.True(await game.CastAsync(caster, spell, dealer, recipient));
        await game.ResolveAsync();
        AssertHit(hits, dealer, recipient, 4);

        ICard FromLibrary(Player player, string name, ZoneType destination)
        {
            var card = Assert.Single(player.Zones.Library.GetCards(), card => card.Name == name);
            game.Services.Zones.MoveCard(card, ZoneType.Library, destination, player);
            return card;
        }
    }

    [Theory]
    [InlineData("Devouring Tendrils")]
    [InlineData("Rabid Bite")]
    [InlineData("Gravitic Punch")]
    [InlineData("Chandra's Ignition")]
    [InlineData("Compel Brutality")]
    public void OtherTargetShapesAndRidersRemainOutsideTheReader(string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var family = new CreaturePowerDamageFamily();
        Assert.All(PrintedLines.Of(row), line => Assert.Null(family.Read(row, line.RecordText)));
    }

    [Theory]
    [InlineData("Rumbling Baloth", "Wall of Stone")]
    [InlineData("Rumbling Baloth", "Forest")]
    [InlineData("Forest", "Wall of Stone")]
    [InlineData("Forest", "Cultivator's Caravan")]
    [InlineData("Cultivator's Caravan", "Forest")]
    public async Task BothTargetsUseTheirCurrentBodyAndOnlyTheDealerDealsDamage(string dealerName, string recipientName)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Doran, the Siege Tower");
        var dealer = Body(game, game.Alice, dealerName, 2, 7);
        game.Services.Effects.Register(AbilityEffects.Grant(dealer, "Lifelink"));
        var recipient = Body(game, game.Bob, recipientName, 1, 8);
        var hits = game.Record<DamageDealtEvent>();
        game.SetTurn(game.Alice, StepStateType.DeclareBlockers);
        var spell = await Cast(game, game.Alice, dealer, recipient);
        var namedDealer = dealer.Ref;
        var namedRecipient = recipient.Ref;
        Assert.Empty(hits);
        game.Services.Effects.Register(PtEffects.BecomesPt(dealer, 3, 7));
        Assert.Equal(7, dealer.CombatDamagePower());

        await game.ResolveAsync();

        AssertHit(hits, dealer, recipient, 3);
        Assert.Equal(3, recipient.MarkedDamage);
        Assert.Equal(0, dealer.MarkedDamage);
        Assert.Equal(23, game.Alice.LifeTotal);
        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.True(game.Services.TurnState.WasDealtDamageBy(namedRecipient, namedDealer, combat: false));
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.ThreeSeats, Partition = CreaturePowerDamageFamily.CreatureOrPlaneswalker)]
    public async Task TheTwoOffersUseTheCastersControllerAndOnlyTheSecondCanNameAPlaneswalker()
    {
        using var game = new TestGame(carol: new());
        var dealer = (Permanent)game.Place(game.Carol, "Grizzly Bears");
        var planeswalker = (Permanent)game.Place(game.Bob, "Liliana of the Veil");
        var ownPlaneswalker = (Permanent)game.Place(game.Carol, "Jace Beleren");
        var thirdSeatsCreature = (Permanent)game.Place(game.Alice, "Wall of Stone");
        game.Place(game.Bob, "Forest");
        game.Place(game.Alice, "Darksteel Citadel");
        var loyalty = planeswalker.Counters.Count(CounterType.Loyalty);
        var ownLoyalty = ownPlaneswalker.Counters.Count(CounterType.Loyalty);
        var hits = game.Record<DamageDealtEvent>();
        var spell = await Cast(game, game.Carol, dealer, planeswalker);

        Assert.Collection(game.Script(game.Carol).TargetRequestsSeen,
            first =>
            {
                Assert.Equal(("target creature you control", 1, 1), (first.Description, first.MinTargets, first.MaxTargets));
                Assert.Same(dealer, Assert.Single(first.LegalCandidates));
            },
            second =>
            {
                Assert.Equal(("target creature or planeswalker you don't control", 1, 1),
                    (second.Description, second.MinTargets, second.MaxTargets));
                Assert.Equal(2, second.LegalCandidates.Count);
                Assert.Contains(planeswalker, second.LegalCandidates);
                Assert.Contains(thirdSeatsCreature, second.LegalCandidates);
            });

        await game.ResolveAsync();

        AssertHit(hits, dealer, planeswalker, 2);
        Assert.Equal(loyalty - 2, planeswalker.Counters.Count(CounterType.Loyalty));
        Assert.Equal(ownLoyalty, ownPlaneswalker.Counters.Count(CounterType.Loyalty));
        Assert.Equal(0, thirdSeatsCreature.MarkedDamage);
        Assert.All(game.Players, player => Assert.Equal(20, player.LifeTotal));
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
    }

    [Fact]
    public async Task ATeammatesCreatureIsOneYouDoNotControl()
    {
        using var game = new TestGame(carol: new(), dave: new(),
            seatTeams: ImmutableDictionary<int, int>.Empty.Add(0, 1).Add(1, 1).Add(2, 2).Add(3, 2));
        var dealer = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var recipient = (Permanent)game.Place(game.Bob, "Wall of Stone");
        var hits = game.Record<DamageDealtEvent>();
        await Cast(game, game.Alice, dealer, recipient);
        await game.ResolveAsync();
        AssertHit(hits, dealer, recipient, 2);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [ProvesFamily(Family, Scenario.ControlChange, Partition = CreaturePowerDamageFamily.CreatureOrPlaneswalker)]
    public async Task CurrentControlMakesTheOriginalTargetsLegalButChangingEitherSlotStopsTheHit(bool changeDealer)
    {
        using var game = new TestGame();
        var dealer = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var recipient = (Permanent)game.Place(game.Alice, "Wall of Stone");
        var dealerControl = ControlEffects.Gain(dealer, game.Alice);
        var recipientControl = ControlEffects.Gain(recipient, game.Bob);
        game.Services.Effects.Register(dealerControl);
        game.Services.Effects.Register(recipientControl);
        var hits = game.Record<DamageDealtEvent>();
        var spell = await Cast(game, game.Alice, dealer, recipient);
        game.Services.Effects.Unregister(changeDealer ? dealerControl : recipientControl);

        await game.ResolveAsync();

        Assert.Empty(hits);
        Assert.Equal(0, recipient.MarkedDamage);
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
        game.Services.Effects.Register(changeDealer ? ControlEffects.Gain(dealer, game.Alice) : ControlEffects.Gain(recipient, game.Bob));
        await Cast(game, game.Alice, dealer, recipient);
        await game.ResolveAsync();
        AssertHit(hits, dealer, recipient, 2);
    }

    [Theory]
    [InlineData(BiteDown, true, true)]
    [InlineData(BiteDown, false, true)]
    [InlineData(BiteDown, true, false)]
    [InlineData(BiteDown, false, false)]
    [InlineData(RamThrough, true, true)]
    [InlineData(RamThrough, false, true)]
    [InlineData(RamThrough, true, false)]
    [InlineData(RamThrough, false, false)]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = CreaturePowerDamageFamily.CreatureOrPlaneswalker)]
    [ProvesFamily(Family, Scenario.LastKnownInformation, Partition = CreaturePowerDamageFamily.TrampleExcess)]
    public async Task NeitherSlotMayUseLastKnownInformationOrATargetThatStoppedBeingACreature(string name, bool changeDealer, bool blink)
    {
        using var game = new TestGame();
        var dealer = (Permanent)game.Place(game.Alice, "Forest");
        var recipient = (Permanent)game.Place(game.Bob, "Forest");
        var dealerType = TypeEffects.AddType(dealer, CardType.Creature);
        var recipientType = TypeEffects.AddType(recipient, CardType.Creature);
        game.Services.Effects.Register(dealerType);
        game.Services.Effects.Register(recipientType);
        game.Services.Effects.Register(PtEffects.AnimatedBasePt(dealer, 3, 7));
        game.Services.Effects.Register(PtEffects.AnimatedBasePt(recipient, 2, 8));
        var hits = game.Record<DamageDealtEvent>();
        game.Services.Effects.Register(AbilityEffects.Grant(dealer, "Trample"));
        var spell = await ScenarioKit.Cast(game, game.Alice, name, "{1}{G}", dealer, recipient);
        var changed = changeDealer ? dealer : recipient;
        var original = changed.Ref;
        if (blink)
        {
            game.Leave(changed, ZoneType.Exile);
            game.Enter(changeDealer ? game.Alice : game.Bob, changed);
            Assert.NotEqual(original, changed.Ref);
            game.Services.Effects.Register(TypeEffects.AddType(changed, CardType.Creature));
            game.Services.Effects.Register(PtEffects.AnimatedBasePt(changed, 3, 7));
            Assert.True(changed.IsEffectivelyCreature());
        }
        else
        {
            game.Services.Effects.Unregister(changeDealer ? dealerType : recipientType);
            Assert.Equal(original, changed.Ref);
            Assert.False(changed.IsEffectivelyCreature());
        }

        await game.ResolveAsync();

        Assert.Empty(hits);
        Assert.Equal(0, recipient.MarkedDamage);
        Assert.Equal(0, game.Services.TurnState.DamageCount);
        Assert.Equal(ZoneType.Graveyard, spell.Zone);
    }

    [Fact]
    [ProvesFamily(Family, Scenario.Copy, Partition = CreaturePowerDamageFamily.CreatureOrPlaneswalker)]
    public async Task ACopyRebindsBothSlotsToItsControllerAndAForkResolvesBothIndependently()
    {
        using var game = new TestGame();
        var firstDealer = (Permanent)game.Place(game.Alice, "Rumbling Baloth");
        var firstRecipient = (Permanent)game.Place(game.Bob, "Wall of Stone");
        var secondDealer = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var secondRecipient = (Permanent)game.Place(game.Alice, "Wall of Stone");
        await Cast(game, game.Alice, firstDealer, firstRecipient);
        game.Script(game.Bob).QueueTargets([secondDealer]);
        game.Script(game.Bob).QueueTargets([secondRecipient]);
        await SpellCopier.PushCopyOfTopSpellAsync(game.Services.Stack, game.Services.Stack.Top!,
            AgentDecisions.Of(game.Script(game.Bob)), game.Context(game.Bob), game.Bob);
        Assert.Equal(2, game.Services.Stack.GetAll().Count());

        var fork = SandboxGame.From(game.Players, new GameRandom(6403), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        Assert.True(fork.State.IsComplete);
        var forkStack = fork.State.Stack!;
        Assert.Same(fork.State.CardMap[secondDealer.InstanceId].Controller, forkStack.Top!.Controller);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        var forkFirst = (Permanent)fork.State.CardMap[firstRecipient.InstanceId];
        var forkSecond = (Permanent)fork.State.CardMap[secondRecipient.InstanceId];
        Assert.Equal((4, 2), (forkFirst.MarkedDamage, forkSecond.MarkedDamage));
        Assert.True(fork.Game.Services.TurnState.WasDealtDamageBy(forkSecond.Ref,
            ((Permanent)fork.State.CardMap[secondDealer.InstanceId]).Ref, combat: false));
        Assert.Equal((0, 0), (firstRecipient.MarkedDamage, secondRecipient.MarkedDamage));

        var hits = game.Record<DamageDealtEvent>();
        await game.ResolveAsync();
        Assert.Collection(hits, hit => CheckHit(hit, secondDealer, secondRecipient, 2),
            hit => CheckHit(hit, firstDealer, firstRecipient, 4));
        Assert.Equal((4, 2), (firstRecipient.MarkedDamage, secondRecipient.MarkedDamage));
    }

    [Theory]
    [InlineData(0, 2)]
    [InlineData(1, 4)]
    [ProvesFamily(Family, Scenario.Replacement, Partition = CreaturePowerDamageFamily.CreatureOrPlaneswalker)]
    public async Task TheRecipientsControllerOrdersReplacementAndOnlyActualDamageGainsLife(int order, int result)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Furnace of Rath");
        var dealer = Body(game, game.Alice, "Giant Spider", 3, 7);
        game.Services.Effects.Register(AbilityEffects.Grant(dealer, "Lifelink"));
        var recipient = (Permanent)game.Place(game.Bob, "Wall of Stone");
        game.Services.Replacements.Register(new PreventNextNDamageToCreatureShield(recipient, 2));
        game.Script(game.Bob).QueueReplacementOrder(order);
        var hits = game.Record<DamageDealtEvent>();
        await Cast(game, game.Alice, dealer, recipient);

        await game.ResolveAsync();

        Assert.Single(game.Script(game.Bob).ReplacementOrdersAsked);
        Assert.Empty(game.Script(game.Alice).ReplacementOrdersAsked);
        AssertHit(hits, dealer, recipient, result);
        Assert.Equal(result, recipient.MarkedDamage);
        Assert.Equal(20 + result, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(-2)]
    [InlineData(0)]
    public async Task NonpositivePowerDealsNoDamage(int power)
    {
        using var game = new TestGame();
        var dealer = Body(game, game.Alice, "Forest", power, 7);
        var recipient = (Permanent)game.Place(game.Bob, "Wall of Stone");
        var hits = game.Record<DamageDealtEvent>();
        await Cast(game, game.Alice, dealer, recipient);
        await game.ResolveAsync();
        Assert.Empty(hits);
        Assert.Equal(0, recipient.MarkedDamage);
    }

    [Theory]
    [InlineData("Deathtouch", ZoneType.Graveyard, 0)]
    [InlineData("Infect", ZoneType.Battlefield, 1)]
    public async Task TheDealersCurrentDamageKeywordApplies(string keyword, ZoneType zone, int minusCounters)
    {
        using var game = new TestGame();
        var dealer = Body(game, game.Alice, "Forest", 1, 7);
        var recipient = (Permanent)game.Place(game.Bob, "Wall of Stone");
        var hits = game.Record<DamageDealtEvent>();
        await Cast(game, game.Alice, dealer, recipient);
        game.Services.Effects.Register(AbilityEffects.Grant(dealer, keyword));

        await game.ResolveAsync();

        AssertHit(hits, dealer, recipient, 1);
        Assert.Equal(zone, recipient.Zone);
        Assert.Equal(minusCounters, recipient.Counters.Count(CounterType.MinusOneMinusOne));
        Assert.Equal(0, recipient.MarkedDamage);
    }

    [Theory]
    [InlineData("Goblin Guide", 0)]
    [InlineData("Grizzly Bears", 2)]
    public async Task ProtectionSeesTheDealerForDamageAndTheSpellForTargeting(string name, int damage)
    {
        using var game = new TestGame();
        var dealer = (Permanent)game.Place(game.Alice, name);
        var recipient = (Permanent)game.Place(game.Bob, "Paladin en-Vec");
        var hits = game.Record<DamageDealtEvent>();
        await Cast(game, game.Alice, dealer, recipient);

        await game.ResolveAsync();

        if (damage == 0) Assert.Empty(hits);
        else AssertHit(hits, dealer, recipient, damage);
        Assert.Equal(damage == 0 ? ZoneType.Battlefield : ZoneType.Graveyard, recipient.Zone);
    }

    private static Permanent Body(TestGame game, Player controller, string name, int power, int toughness)
    {
        var card = (Permanent)game.Place(controller, name);
        if (name is "Forest" or "Cultivator's Caravan")
        {
            Assert.IsNotAssignableFrom<Creature>(card);
            game.Services.Effects.Register(TypeEffects.AddType(card, CardType.Creature));
            game.Services.Effects.Register(PtEffects.AnimatedBasePt(card, power, toughness));
        }
        else
            game.Services.Effects.Register(PtEffects.BecomesPt(card, power, toughness));
        return card;
    }

    private static Task<Card> Cast(TestGame game, Player caster, Permanent dealer, Permanent recipient) =>
        ScenarioKit.Cast(game, caster, BiteDown, "{1}{G}", dealer, recipient);

    private static void AssertHit(IReadOnlyList<DamageDealtEvent> hits, Permanent dealer, Permanent recipient, int amount) =>
        CheckHit(Assert.Single(hits), dealer, recipient, amount);

    private static void CheckHit(DamageDealtEvent hit, Permanent dealer, Permanent recipient, int amount)
    {
        Assert.Same(dealer, hit.SourceCard);
        Assert.Same(dealer.Controller, hit.DealingController);
        Assert.Same(recipient, hit.TargetCard);
        Assert.Equal(amount, hit.Amount);
        Assert.Equal(DamageType.Ability, hit.DamageType);
    }
}
