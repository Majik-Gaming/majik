using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Players;
using Xunit;
using Majik.TestSupport;

namespace Majik.Core.Tests.Effects;

/// <summary>
/// #3991 — the one damage funnel: its source (explicit, else the resolving
/// object's source), the bus applied once, and the source rules read in one
/// place (lifelink, deathtouch, wither, infect) for noncombat damage too.
/// </summary>
public class DamageFunnelTests
{
    private readonly TestGame _game = new();

    private sealed class Recorder : IReplacementEffect<DamageIntent>
    {
        public List<DamageIntent> Seen { get; } = new();
        public bool Prevent { get; init; }
        public bool OneShot => false;
        public object? Tag => this;
        public bool Applies(DamageIntent intent, IReadOnlyList<object> history) { Seen.Add(intent); return Prevent; }
        public DamageIntent? Replace(DamageIntent intent, IReadOnlyList<object> history) => null;
    }

    // A prevention that stays past the turn.
    private sealed class PreventAll : IDamagePrevention
    {
        public bool OneShot => false;
        public object? Tag => this;
        public bool Applies(DamageIntent intent, IReadOnlyList<object> history) => true;
        public DamageIntent? Replace(DamageIntent intent, IReadOnlyList<object> history) => null;
    }

    private static Creature Bear(Player? controller = null)
    {
        var c = new Creature("Grizzly Bears", "{1}{G}", 2, 2);
        if (controller != null) { c.SetOwner(controller); c.SetController(controller); }
        return c;
    }

    [Fact]
    public void AnExplicitSource_IsTheIntentsSource_AndTheBusAppliesOnce()
    {
        var bus = _game.Services.Replacements;
        var recorder = new Recorder();
        bus.Register(recorder);
        var source = new Instant("Lightning Bolt", "{R}");
        var target = Bear();

        DamageFunnel.Deal(target, 3, source, bus: bus).Should().Be(3);

        recorder.Seen.Should().ContainSingle().Which.Source.Should().BeSameAs(source);
        recorder.Seen[0].IsCombatDamage.Should().BeFalse();
        target.Damage.Should().Be(3);
    }

    [Fact]
    public void WithNoExplicitSource_TheResolvingObjectsSourceIsUsed_AndNestingRestoresIt()
    {
        var bus = _game.Services.Replacements;
        var recorder = new Recorder();
        bus.Register(recorder);
        var outer = new Instant("Lightning Bolt", "{R}");
        var inner = new Instant("Shock", "{R}");

        using (DamageSourceScope.Enter(outer))
        {
            using (DamageSourceScope.Enter(inner))
                DamageFunnel.Deal(Bear(), 1, bus: bus);
            DamageFunnel.Deal(Bear(), 1, bus: bus);
        }
        DamageSourceScope.Current.Should().BeNull();

        recorder.Seen.Select(i => i.Source).Should().Equal(inner, outer);
    }

    [Fact]
    public void AnAbilityUsesItsSourcesLastControllerAfterTheCardReturns()
    {
        var bear = _game.Place(_game.Alice, Bear(_game.Alice));
        var ability = new ActivatedAbility(bear, _game.Alice) { SourceObject = bear.Ref };
        bear.ChangeController(_game.Bob);
        _game.Leave(bear, Majik.Core.Zones.ZoneType.Hand);
        _game.Enter(_game.Alice, bear);
        using var scope = DamageSourceScope.Enter(ability);
        Assert.Same(_game.Alice, bear.Controller);
        Assert.Same(_game.Bob, DamageSourceInfo.Of(bear).Controller);
        Assert.Same(_game.Alice, DamageSourceInfo.Of(Bear(_game.Alice)).Controller);
    }

    // Rules 608.2h, 702.15c-d: the card was exiled to pay for its own ability, and its printed lifelink functioned there.
    [Fact]
    public async Task ACardExiledFromTheGraveyardForItsOwnAbilityKeepsItsPrintedLifelink()
    {
        var card = Bear(_game.Alice);
        card.AddAbility(new KeywordAbility("Lifelink", card, _game.Alice));
        var ability = new ActivatedAbility(card, _game.Alice, costs: [new Majik.Core.Costs.ExileSelfFromGraveyardCost(card)],
            effects: [new Effect("It deals 1 damage to Bob", () => Majik.Core.Primitives.Fx.DealDamageAny(_game.Bob, 1))])
        {
            ActivatedFrom = Majik.Core.Zones.ZoneType.Graveyard,
        };
        card.AddAbility(ability);
        _game.Place(_game.Alice, card, Majik.Core.Zones.ZoneType.Graveyard);

        (await _game.ActivateAsync(_game.Alice, ability)).Should().BeTrue();
        card.Zone.Should().Be(Majik.Core.Zones.ZoneType.Exile);
        await _game.ResolveAsync();

        (_game.Alice.LifeTotal, _game.Bob.LifeTotal).Should().Be((21, 19));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnAwaitedReplacementCanRedirectButCannotDamageAReturningObject(bool redirect)
    {
        var original = _game.Place(_game.Alice, Bear(_game.Alice));
        var other = _game.Place(_game.Bob, Bear(_game.Bob));
        var hits = _game.Record<DamageDealtEvent>();
        _game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
            (_, _) => true, (_, _) => throw new InvalidOperationException("Expected the awaited replacement"),
            async (intent, _, _) =>
            {
                await Task.Yield();
                _game.Leave(original, Majik.Core.Zones.ZoneType.Hand);
                _game.Enter(_game.Alice, original);
                return redirect ? intent with { TargetCreature = other } : intent;
            }));
        var context = new ResolutionContext(_game.Alice, null, _game.Context(), []);
        var dealt = await DamageFunnel.DealWithResultAsync(original, 1, context, source: _game.Alice);
        Assert.Equal(0, original.MarkedDamage);
        Assert.Equal(redirect ? 1 : 0, other.MarkedDamage);
        Assert.Equal(redirect ? 1 : 0, hits.Count);
        Assert.Equal(redirect ? other : null, dealt.Recipient);
    }

    [Fact]
    public async Task AnIllegalPickOrDepartedPlayerNeverStartsDamage()
    {
        var context = new ResolutionContext(_game.Alice, null, _game.Context(), []);
        var withoutSource = _game.Record<DamageWithoutSourceEvent>();
        var hits = _game.Record<DamageDealtEvent>();
        _game.Bob.MarkLost();
        foreach (var target in new object[] { Majik.Core.Spells.IllegalTarget.Instance, _game.Bob })
            Assert.Equal(0, (await DamageFunnel.DealWithResultAsync(target, 2, context)).Amount);
        Assert.Empty(withoutSource);
        Assert.Empty(hits);
    }

    [Fact]
    public void APreventedIntent_DealsNothing()
    {
        var bus = _game.Services.Replacements;
        bus.Register(new Recorder { Prevent = true });
        var target = Bear();

        DamageFunnel.Deal(target, 3, new Instant("Lightning Bolt", "{R}"), bus: bus).Should().Be(0);

        target.Damage.Should().Be(0);
    }

    [Fact]
    public void AnAlreadyFilteredIntent_IsNotFilteredAgain()
    {
        var bus = _game.Services.Replacements;
        var recorder = new Recorder();
        bus.Register(recorder);

        DamageFunnel.Deal(Bear(), 2, new Instant("Lightning Bolt", "{R}"), bus: bus, alreadyFiltered: true);

        recorder.Seen.Should().BeEmpty();
    }

    [Fact]
    public void DamageToAPlaneswalker_RemovesLoyalty_AndThePlaneswalkerIsTheIntentsTarget()
    {
        var bus = _game.Services.Replacements;
        var recorder = new Recorder();
        bus.Register(recorder);
        var walker = _game.Place(_game.Alice, new Planeswalker("Test Walker", "{2}{W}", 4));

        DamageFunnel.Deal(walker, 3, new Instant("Lightning Bolt", "{R}"), bus: bus);

        walker.Loyalty.Should().Be(1);
        recorder.Seen.Should().ContainSingle().Which.TargetPlaneswalker.Should().BeSameAs(walker);
    }

    [Fact]
    public void NoncombatDamage_FromALifelinkDeathtouchSource_GainsLife_AndMarksForDestruction()
    {
        var alice = _game.Alice;
        var source = Bear(alice);
        source.AddAbility(new KeywordAbility("Lifelink"));
        source.AddAbility(new KeywordAbility("Deathtouch"));
        var target = new Creature("Colossal Dreadmaw", "{4}{G}{G}", 6, 6);

        DamageFunnel.Deal(target, 1, source, bus: _game.Services.Replacements);

        alice.LifeTotal.Should().Be(21, "CR 702.15b — lifelink applies to any damage");
        target.MarkedForDestructionByDeathtouch.Should().BeTrue("CR 702.2b — any damage from a deathtouch source");
    }

    [Fact]
    public void DamageWithNoDeterminableSource_IsReported()
    {
        // The game's bus is the default one, where a sourceless damage is reported.
        var seen = _game.Record<DamageWithoutSourceEvent>();
        var target = Bear();
        DamageFunnel.Deal(target, 2);
        seen.Should().ContainSingle().Which.Amount.Should().Be(2);
        target.Damage.Should().Be(2, "the damage is still dealt; the report is the guard failure");
    }

    // ── #3991 G2: one damage event per funnel call ─────────────────────────

    /// <summary>Every damage the funnel deals publishes exactly one damage
    /// event, with its source and the amount dealt, whatever the target; a
    /// prevented damage publishes none.</summary>
    [Fact]
    public void EachFunnelCall_PublishesExactlyOneDamageEvent_AndNoneWhenPrevented()
    {
        var alice = _game.Alice;
        var bob = _game.Bob;
        var events = _game.Services.EventBus;
        var dealt = new List<DamageDealtEvent>();
        events.Subscribe<DamageDealtEvent>(dealt.Add);
        events.Subscribe<CombatDamageDealtEvent>(dealt.Add);
        var bolt = new Instant("Lightning Bolt", "{R}");
        bolt.SetOwner(alice); bolt.SetController(alice);
        var bear = Bear(bob);
        var attacker = Bear(alice);

        DamageFunnel.Deal(bear, 1, bolt, events: events);
        DamageFunnel.Deal(bob, 2, bolt, events: events);
        DamageFunnel.Deal(bob, 2, attacker, combat: true, events: events);

        dealt.Should().HaveCount(3, "one event per damage dealt");
        dealt[0].Should().Match<DamageDealtEvent>(e => e.SourceCard == bolt && e.TargetCard == bear && e.Amount == 1 && e.DamageType == DamageType.Spell);
        dealt[1].Should().Match<DamageDealtEvent>(e => e.SourceCard == bolt && e.TargetPlayer == bob && e.Amount == 2);
        dealt[2].Should().BeOfType<CombatDamageDealtEvent>().Which.Amount.Should().Be(2);

        var shield = _game.Services.Replacements;
        shield.Register(new Recorder { Prevent = true });
        DamageFunnel.Deal(bob, 3, bolt, bus: shield, events: events).Should().Be(0);
        dealt.Should().HaveCount(3, "prevented damage is not dealt, so no event (CR 615.5)");
    }

    /// <summary>CR 615.12 — where damage can't be prevented, a prevention is
    /// skipped and the damage is dealt; a replacement that is not a
    /// prevention still applies.</summary>
    [Fact]
    public void DamageThatCantBePrevented_SkipsPreventions_ButNotOtherReplacements()
    {
        var bob = _game.Bob;
        var bolt = new Instant("Lightning Bolt", "{R}");
        var bus = _game.Services.Replacements;
        bus.Register<DamageIntent>(new PreventAll());
        bus.RegisterSuppressor(new DamageCantBePreventedThisTurn());

        DamageFunnel.Deal(bob, 3, bolt, bus: bus).Should().Be(3);
        bob.LifeTotal.Should().Be(17);

        bus.Register<DamageIntent>(new DamageDoubleReplacement(_ => true));
        DamageFunnel.Deal(bob, 1, bolt, bus: bus).Should().Be(2, "doubling is a replacement, not a prevention");

        bus.ExpireEndOfTurn();
        DamageFunnel.Deal(bob, 3, bolt, bus: bus).Should().Be(0, "the suppression ends with the turn, so the shield prevents again");
    }

    /// <summary>CR 615.12 — a prevention a legacy face factory registered is bound to its printed face
    /// (CR 712.6c, the same wrapper a definition's static prevention and a copied face get): it is still a
    /// prevention, so damage that can't be prevented skips it (#5790).</summary>
    [Fact]
    public void DamageThatCantBePrevented_SkipsAPreventionBoundToAPrintedFace()
    {
        var bob = _game.Bob;
        var bolt = new Instant("Lightning Bolt", "{R}");
        var bearer = _game.Place(_game.Alice, new Creature("Shield bearer", "", 1, 1));
        var bus = _game.Services.Replacements;
        var start = bus.Count;
        bus.Register<DamageIntent>(new PreventAll());
        bus.BindToPrintedFace(start, bearer, bearer.UpFaceOrdinal);
        bus.Registered<DamageIntent>().Should().Contain(e => e is Majik.Core.Definitions.IFaceReplacement);

        DamageFunnel.Deal(bob, 3, bolt, bus: bus).Should().Be(0, "on the face it is printed on, it prevents");

        bus.RegisterSuppressor(new DamageCantBePreventedThisTurn());
        DamageFunnel.Deal(bob, 3, bolt, bus: bus).Should().Be(3, "the face-bound shield is a prevention (CR 615.12)");
    }
}
