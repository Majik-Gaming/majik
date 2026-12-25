using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;
using Majik.TestSupport;

namespace Majik.Core.Tests.Costs;

/// <summary>
/// Tests for <see cref="KickerAdditionalCost"/> — CR 702.33 additive
/// optional cast cost. Covers its mana in the total cost and what paying
/// that total does, the cast-pipeline
/// integration with a printed kicker, the bot-side
/// <see cref="KickerAltCostProbe"/> discovery surface, and the
/// <see cref="Card.WasKicked"/> going with the spell as it leaves the
/// stack, so it doesn't leak to copies / blinks (CR 400.7).
/// </summary>
public class KickerAdditionalCostTests
{
    private readonly TestGame _game = new();
    private Majik.Core.Stack.Stack _stack => _game.Services.Stack;
    private Player _alice => _game.Alice;
    private Player _bob => _game.Bob;

    private Card Burst() => (Card)_game.Game.CreateCard(_alice, "Burst Lightning");

    // ── Construction ─────────────────────────────────────────────────────────

    [Fact]
    public void Constructor_NullCard_Throws()
    {
        Action act = () => new KickerAdditionalCost(null!, ManaCost.Parse("{4}"));
        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void Constructor_NullCost_Throws()
    {
        var bl = Burst();
        Action act = () => new KickerAdditionalCost(bl, null!);
        act.Should().Throw<ArgumentNullException>();
    }

    [Fact]
    public void Description_IsKickerLabelWithCost()
    {
        var bl = Burst();
        var cost = new KickerAdditionalCost(bl, ManaCost.Parse("{4}"));
        cost.Description.Should().StartWith("Kicker");
        cost.Description.Should().Contain("4");
    }

    // ── The kicked total cost (CR 601.2f-h) ──────────────────────────────────

    [Fact]
    public void TheKickedTotal_IsPayable_WithTheManaForIt()
    {
        var bl = Burst();
        _alice.AddManaToPool(ManaCost.Parse("{4}{R}"));

        var cost = new KickerAdditionalCost(bl, ManaCost.Parse("{4}"));
        TestPayments.CanPayCast(_alice, bl, cost).Should().BeTrue();
    }

    [Fact]
    public void TheKickedTotal_IsNotPayable_ShortOfTheKickerMana()
    {
        var bl = Burst();
        _alice.AddManaToPool(ManaCost.Parse("{R}"));

        var cost = new KickerAdditionalCost(bl, ManaCost.Parse("{4}"));
        TestPayments.CanPayCast(_alice, bl).Should().BeTrue();
        TestPayments.CanPayCast(_alice, bl, cost).Should().BeFalse();
    }

    [Fact]
    public void PayingTheKickedTotal_SpendsTheKickerMana_AndStampsCardWasKicked()
    {
        var bl = Burst();
        _alice.AddManaToPool(ManaCost.Parse("{4}{R}"));
        bl.WasKicked.Should().BeFalse();

        var cost = new KickerAdditionalCost(bl, ManaCost.Parse("{4}"));
        TestPayments.PayCast(_alice, bl, cost).Paid.Should().BeTrue();

        bl.WasKicked.Should().BeTrue();
        // Mana pool drained.
        _alice.ManaPool.IsEmpty.Should().BeTrue();
    }

    [Fact]
    public void PayingTheKickedTotal_ShortOfMana_PaysNothing_AndDoesNotStamp()
    {
        var bl = Burst();
        _alice.AddManaToPool(ManaCost.Parse("{R}"));

        var cost = new KickerAdditionalCost(bl, ManaCost.Parse("{4}"));
        TestPayments.PayCast(_alice, bl, cost).Paid.Should().BeFalse();

        // CR 601.2h — no partial payment, and no stamp.
        bl.WasKicked.Should().BeFalse();
        _alice.ManaPool.Total.Should().Be(1);
    }

    // ── Burst Lightning cast-pipeline integration ────────────────────────────

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 4)]
    public async Task Cast_PaysTheTotalAndClearsTheKickAfterResolution(bool kicked, int damage)
    {
        var life = _bob.LifeTotal;
        var card = _game.Place(_alice, "Burst Lightning", ZoneType.Hand);
        _game.AddMana(_alice, kicked ? "4R" : "R");
        _game.Script(_alice).QueueTargets([_bob]);
        Assert.True(await _game.ActAsync(_alice, new PriorityAction.CastSpell(card, [],
            AdditionalCosts: kicked ? [PrintedCastCosts.Kicker(card)!] : [])));
        Assert.Equal(kicked, Assert.IsType<Majik.Core.Spells.Spell>(_stack.Top).WasKicked);
        Assert.Equal(kicked, card.WasKicked);
        Assert.True(_alice.ManaPool.IsEmpty);
        await _game.ResolveAsync();
        Assert.Equal(life - damage, _bob.LifeTotal);
        Assert.Equal(ZoneType.Graveyard, card.Zone);
        Assert.False(card.WasKicked); // CR 400.7
    }

    // ── Bot probe discovery ──────────────────────────────────────────────────

    [Fact]
    public void Probe_SurfacesBurstLightningKickerCost()
    {
        var bl = Burst();
        _game.Place(_alice, bl, ZoneType.Hand);

        var probe = new KickerAltCostProbe();
        var cost = probe.KickerCostFor(bl, _alice);

        cost.Should().NotBeNull();
        cost!.Should().Be(ManaCost.Parse("{4}"));
    }

    [Fact]
    public void Probe_ReturnsNullForNonKickerCard()
    {
        var random = new Instant("Lightning Bolt", "{R}");
        random.SetOwner(_alice);
        _game.Place(_alice, random, ZoneType.Hand);

        var probe = new KickerAltCostProbe();
        probe.KickerCostFor(random, _alice).Should().BeNull();
    }

    [Fact]
    public void Probe_DoesNotSurfaceFromGraveyard()
    {
        var bl = Burst();
        _game.Place(_alice, bl, ZoneType.Graveyard);

        var probe = new KickerAltCostProbe();
        probe.KickerCostFor(bl, _alice).Should().BeNull();
    }

    [Fact]
    public void Probe_DoesNotSurfaceForNonOwner()
    {
        var bl = Burst();
        _game.Place(_alice, bl, ZoneType.Hand);

        var probe = new KickerAltCostProbe();
        probe.KickerCostFor(bl, _bob).Should().BeNull();
    }

    [Fact]
    public void Probe_BuildsAdditionalCost_ForKickerCard()
    {
        var bl = Burst();

        var probe = new KickerAltCostProbe();
        var built = probe.BuildAdditionalCost(bl);

        built.Should().NotBeNull();
        built!.Description.Should().Contain("Kicker");
    }

    [Fact]
    public void Probe_AlwaysYieldsZeroAlternativeCostCandidates()
    {
        // Kicker is an additional cost, not an alternative cost —
        // mirrors CascadeAltCostProbe's discovery-only posture.
        var bl = Burst();
        _game.Place(_alice, bl, ZoneType.Hand);

        var ctx = new GameContext(_alice, new[] { _alice, _bob },
            _alice, 1, StepStateType.PreCombatMain, _stack);

        var probe = new KickerAltCostProbe();
        probe.CandidatesFor(bl, _alice, ctx).Should().BeEmpty();
    }

    [Fact]
    public void DefaultRegistry_RegistersKickerProbe()
    {
        var registry = AlternativeCostProbeRegistry.CreateDefault();
        registry.Probes.OfType<KickerAltCostProbe>().Should().HaveCount(1);
    }
}
