using FluentAssertions;
using Majik.Core.Costs;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Abilities;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;
using Majik.TestSupport;

namespace Majik.Core.Tests.Keywords;

/// <summary>
/// CR 702.35 — Madness fires on effect and cost discards. These tests drive the production discard
/// chokepoint <see cref="Fx.DiscardCard"/> (the funnel every effect / cost
/// discard routes through) with a bus-wired <see cref="ZoneService"/> in the
/// <see cref="ZoneServiceRegistry"/> — exactly the wiring the live engine
/// installs at game start — and assert a discarded Madness card lands in EXILE
/// (CR 702.35b) with its madness ability waiting (CR 702.35a), while a
/// non-Madness card still funnels to the graveyard.
/// </summary>
public sealed class MadnessDiscardFunnelTests
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;

    private (IEventBus bus, ZoneService zones) WireGame()
    {
        var bus = _game.Services.EventBus;
        var zones = _game.Services.Zones;
        return (bus, zones);
    }

    private Card NewInHand(string name)
    {
        var c = new Card(name, "");
        c.SetOwner(_alice);
        _game.Place(_alice, c, ZoneType.Hand);
        return c;
    }

    [Fact]
    public void EffectDiscard_OfMadnessCard_GoesToExile_NotGraveyard()
    {
        WireGame();
        // Build the physical card with its printed madness cost.
        var temper = _game.Place(_alice, "Fiery Temper", ZoneType.Hand);

        // An effect discards it — Fx.Discard is
        // the effect-discard funnel (Mind Rot, Liliana +1, connive, etc.).
        Fx.DiscardCard(_alice, temper, wasCost: false);

        temper.Zone.Should().Be(ZoneType.Exile,
            "a discarded Madness card is exiled instead of going to the graveyard (CR 702.35b)");
        _alice.Zones.Graveyard.GetCards().Should().NotContain(temper);
        _alice.Zones.Exile.GetCards().Should().Contain(temper);
    }

    [Fact]
    public void EffectDiscard_OfMadnessCard_QueuesTheMadnessAbility()
    {
        WireGame();
        var temper = _game.Place(_alice, "Fiery Temper", ZoneType.Hand);

        Fx.DiscardCard(_alice, temper, wasCost: false);

        _game.Services.Triggers.PendingCount.Should().Be(1, "CR 702.35a: madness is a triggered ability");
        temper.RuntimeExileCastAllowedCaster.Should().BeNull("nothing lets the card be cast from priority");
    }

    [Fact]
    public async Task DiscardChoice_OfMadnessCard_RoutesToExile_ViaTheEffectFunnel()
    {
        // DiscardChoice is the EFFECT-discard funnel (Mind Rot, Liliana
        // +1, connive's discard leg, …). It
        // must route the same madness behaviour through DiscardCard.
        WireGame();
        var temper = _game.Place(_alice, "Fiery Temper", ZoneType.Hand);

        var discarded = await DiscardChoice.DiscardAsync(ResolutionContext.For(_alice, null, null, null), _alice, 1);

        discarded.Should().ContainSingle().Which.Should().BeSameAs(temper);
        temper.Zone.Should().Be(ZoneType.Exile, "an effect discard of a madness card exiles it");
        _game.Services.Triggers.PendingCount.Should().Be(1);
    }

    [Fact]
    public void EffectDiscard_OfNonMadnessCard_GoesToGraveyard()
    {
        WireGame();
        var plain = NewInHand("Plain Spell");

        Fx.DiscardCard(_alice, plain, wasCost: false);

        plain.Zone.Should().Be(ZoneType.Graveyard,
            "a non-Madness card still funnels to the graveyard");
        plain.RuntimeExileCastAllowedCaster.Should().BeNull("no madness window for a plain card");
    }

    [Fact]
    public void EffectDiscard_StillPublishesDiscardedEvent_ForMadnessCard()
    {
        var (bus, _) = WireGame();
        var captured = new List<DiscardedEvent>();
        bus.Subscribe<DiscardedEvent>(captured.Add);

        var temper = _game.Place(_alice, "Fiery Temper", ZoneType.Hand);

        Fx.DiscardCard(_alice, temper, wasCost: false);

        captured.Should().ContainSingle("discard-matters triggers must still fire on a madness discard");
        captured[0].Card.Should().BeSameAs(temper);
        captured[0].Player.Should().BeSameAs(_alice);
    }

    [Fact]
    public void CostDiscard_OfMadnessCard_GoesToExile_AndIsACost()
    {
        var (bus, _) = WireGame();
        var captured = new List<DiscardedEvent>();
        bus.Subscribe<DiscardedEvent>(captured.Add);

        var temper = _game.Place(_alice, "Fiery Temper", ZoneType.Hand);

        // A discard COST (e.g. Wild Mongrel "discard a card:") routes the same
        // funnel with wasCost: true.
        Fx.DiscardCard(_alice, temper, wasCost: true);

        temper.Zone.Should().Be(ZoneType.Exile);
        _game.Services.Triggers.PendingCount.Should().Be(1);
        captured.Should().ContainSingle();
        captured[0].WasCost.Should().BeTrue("a discard cost is paid as a cost");
    }

    [Theory]
    [InlineData("Fiery Temper")]
    [InlineData("Alms of the Vein")]
    public async Task MadnessAbility_WithoutACast_PutsTheCardIntoTheGraveyard(string name)
    {
        WireGame();
        var card = _game.Place(_alice, name, ZoneType.Hand);
        Fx.DiscardCard(_alice, card, wasCost: false);
        card.Zone.Should().Be(ZoneType.Exile);

        await _game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Graveyard);
    }

    [Theory]
    [InlineData("Fiery Temper", "{R}")]
    [InlineData("Alms of the Vein", "{B}")]
    [InlineData("Call to the Netherworld", "{0}")]
    [InlineData("Emrakul, the World Anew", "{C}{C}{C}{C}{C}{C}")]
    public void ThePhysicalPrintSuppliesTheLegacyPrice(string name, string price)
    {
        var card = _game.Place(_alice, name, ZoneType.Hand);
        card.PrintedMadnessCost.Should().Be(ManaCost.Parse(price));
    }

    [Fact]
    public void ANameAloneDoesNotHaveMadness()
    {
        var imitation = NewInHand("Fiery Temper");
        Fx.DiscardCard(_alice, imitation, wasCost: false);
        imitation.Zone.Should().Be(ZoneType.Graveyard);
        _game.Services.Triggers.PendingCount.Should().Be(0);
    }

    [Fact]
    public void MadnessAltCost_RejectsCast_FromHand()
    {
        var alice = _game.Alice;
        var card = _game.Place(alice, new Instant("Fiery Temper", "1RR") { Owner = alice }, ZoneType.Hand);
        var cost = new MadnessAlternativeCost(ManaCost.Parse("{R}"));

        cost.CanCastFor(card, alice).Should().BeFalse(
            "madness only permits casting from exile, not from hand");
    }
}
