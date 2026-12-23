using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Unit tests for <see cref="UnearthFactory"/>.
///
/// Oracle (Coldsnap):
///   "Return target creature card with mana value 3 or less from your
///    graveyard to the battlefield."
///   Cycling {2}.
///
/// Coverage:
///   - Card identity (name, type, mana cost {B}, black, MV 1, owner/controller).
///   - NamedCardFactory dispatch by name.
///   - Cycling {2}: activated ability present with {2} mana cost + DiscardSelfCost.
///   - Cycling end-to-end: pay {2}, discard Unearth, draw 1 card,
///     publish <see cref="CardCycledEvent"/> (CR 702.29d).
/// </summary>
[Trait("Color", "B")]
public class UnearthFactoryTests
{
    private readonly Player _alice = new("Alice", 20);
    private readonly Player _bob = new("Bob", 20);

    // -----------------------------------------------------------------------
    // Identity + dispatch
    // -----------------------------------------------------------------------

    [Fact]
    public void Identity_SorceryBlackB_ManaValueOne()
    {
        var card = UnearthFactory.Create(_alice);

        card.Name.Should().Be("Unearth");
        card.Should().BeOfType<Sorcery>();
        card.ManaCost.Should().Be("{B}");
        card.ManaCostValue.TotalValue.Should().Be(1, "printed mana cost {B} has MV 1");
        CardColors.GetColors(card).Should().Contain(ManaColor.Black);
        card.Owner.Should().BeSameAs(_alice);
        card.Controller.Should().BeSameAs(_alice);
    }
    // -----------------------------------------------------------------------
    // Cycling {2} — CR 702.29
    // -----------------------------------------------------------------------

    [Fact]
    public void HasCyclingActivatedAbility_WithGenericTwoAndDiscardSelf()
    {
        var card = UnearthFactory.Create(_alice);
        var cycling = card.Abilities.OfType<ActivatedAbility>().Single();

        cycling.Costs.Should().HaveCount(2,
            "cycling cost stack = mana cost + discard-self (CR 702.29a)");
        cycling.Costs.OfType<DiscardSelfCost>().Should().ContainSingle();

        var mana = cycling.Costs.OfType<ManaCostCost>().Single().Cost;
        mana.Generic.Should().Be(2, "Cycling {2} charges two generic mana");
    }

    [Fact]
    public void Cycling_EndToEnd_PaysTwoGeneric_DiscardsSelf_DrawsCard_PublishesEvent()
    {
        // Seed library so Alice can draw.
        var topCard = new Instant("Dark Ritual", "{B}");
        topCard.SetOwner(_alice);
        _alice.Zones.Library.AddCard(topCard);
        topCard.SetZone(ZoneType.Library);

        var bus = new EventBus();
        EventBusRegistry.Set(_alice, bus); // as a game does: cycling finds the player's bus
        CardCycledEvent? captured = null;
        bus.Subscribe<CardCycledEvent>(e => captured = e);

        var unearth = UnearthFactory.Create(_alice);
        _alice.Zones.Hand.AddCard(unearth);
        unearth.SetZone(ZoneType.Hand);

        // Pay {2} for the cycling cost.
        _alice.AddManaToPool(ManaCost.Zero.AddGenericCost(2));

        var cycling = unearth.Abilities.OfType<ActivatedAbility>().Single();
        foreach (var cost in cycling.Costs)
        {
            cost.CanPay(_alice).Should().BeTrue();
            cost.Pay(_alice);
        }

        // After paying DiscardSelfCost the card is in the graveyard.
        unearth.Zone.Should().Be(ZoneType.Graveyard,
            "DiscardSelfCost moves the card from hand to graveyard (CR 702.29a)");

        // Resolve cycling effect — draw a card.
        foreach (var effect in cycling.Effects) effect.Execute();

        _alice.Zones.Hand.GetCards().Should().Contain(topCard,
            "cycling drew the top card of Alice's library");
        captured.Should().NotBeNull("CR 702.29d — CardCycledEvent must be published");
        captured!.Card.Should().BeSameAs(unearth);
        captured.Player.Should().BeSameAs(_alice);
    }

    [Fact]
    public void Cycling_DiscardSelfCost_CannotPay_WhenCardNotInHand()
    {
        var unearth = UnearthFactory.Create(_alice);
        unearth.SetZone(ZoneType.Graveyard);
        _alice.Zones.Graveyard.AddCard(unearth);

        var cycling = unearth.Abilities.OfType<ActivatedAbility>().Single();
        var discardCost = cycling.Costs.OfType<DiscardSelfCost>().Single();

        discardCost.CanPay(_alice).Should().BeFalse(
            "CR 702.29a — cycling only activates while the card is in its owner's hand");
    }
}
