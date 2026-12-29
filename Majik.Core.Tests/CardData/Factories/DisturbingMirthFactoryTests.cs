using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Xunit;
using Majik.TestSupport;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Tests for Disturbing Mirth (Duskmourn: House of Horror, {B}{R}).
///
/// Oracle (Scryfall-verified, embedded seed):
///   "When this enchantment enters, you may sacrifice another enchantment or
///    creature. If you do, draw two cards.
///    When you sacrifice this enchantment, manifest dread."
///
/// Coverage (unique behaviour only — CardFactoryContractTests already asserts
/// dispatch + well-formedness):
/// - Identity: {B}{R} Enchantment shape.
/// - The entry trigger draws two when its controller sacrifices another creature or enchantment (CR 118.12a).
/// - ETB "another" excludes Disturbing Mirth itself (CR 109.2): a lone
///   Disturbing Mirth on the battlefield finds nothing to sacrifice → no draw.
/// - Self-sacrifice manifest-dread trigger fires on the live bus only when
///   THIS card is sacrificed (CR 603.6b / 701.16 / 701.59).
/// </summary>
[Trait("Color", "M")]
public class DisturbingMirthFactoryTests
{
    private readonly Player _alice = new("Alice", 20);
    private readonly Player _bob = new("Bob", 20);

    // -----------------------------------------------------------------------
    // Identity
    // -----------------------------------------------------------------------

    [Fact]
    public void Create_HasEnchantmentShape()
    {
        var mirth = DisturbingMirthFactory.Create(_alice);

        mirth.Should().BeOfType<Enchantment>();
        mirth.Name.Should().Be("Disturbing Mirth");
        mirth.HasType(CardType.Enchantment).Should().BeTrue();
        mirth.ManaCost.Should().Be("{B}{R}");
        mirth.ManaCostValue.TotalValue.Should().Be(2);
        mirth.Owner.Should().BeSameAs(_alice);
        mirth.Controller.Should().BeSameAs(_alice);

        // Two triggers attached: ETB + self-sacrifice.
        mirth.Abilities.OfType<TriggeredAbility>().Should().HaveCount(2);
    }

    // -----------------------------------------------------------------------
    // ETB — you may sacrifice another enchantment or creature; draw two
    // -----------------------------------------------------------------------

    [Theory]
    [InlineData(null, true, 0)]
    [InlineData("Grizzly Bears", true, 2)]
    [InlineData("Honor of the Pure", true, 2)]
    [InlineData("Grizzly Bears", false, 0)]
    public async Task EntryBuysTwoCardsOnlyWithAnotherPermanent(string? name, bool pays, int draws)
    {
        using var game = new TestGame();
        var payer = game.Alice;
        for (var i = 0; i < 3; i++) game.Place(payer, "Forest", ZoneType.Library);
        var fodder = name is null ? null : game.Place(payer, name);
        game.Script(payer).QueueYesNo(pays);

        var mirth = await game.EnterAsync(payer, "Disturbing Mirth");
        await game.ResolveAsync();

        Assert.True(mirth.IsPresentOnBattlefield);
        Assert.Equal(draws, payer.Zones.Hand.Count);
        if (fodder is not null)
            Assert.Equal(draws == 0 ? ZoneType.Battlefield : ZoneType.Graveyard, fodder.Zone);
    }

    // -----------------------------------------------------------------------
    // Self-sacrifice — manifest dread
    // -----------------------------------------------------------------------

    [Fact]
    public void SelfSacrificeTrigger_LiveBus_FiresOnlyWhenThisCardIsSacrificed()
    {
        var game = new TestGame();
        var alice = game.Alice;
        var triggers = game.Services.Triggers;

        var mirth = game.Place(alice, "Disturbing Mirth");

        // A different permanent's sacrifice must NOT fire Disturbing Mirth's
        // self-sacrifice trigger (it scopes to SacrificedCard == this card).
        var other = game.Place(alice, "Grizzly Bears");

        Majik.Core.Primitives.Fx.Sacrifice(other);
        triggers.PendingCount.Should().Be(0,
            "sacrificing another permanent does not fire \"When you sacrifice THIS enchantment\".");

        // Sacrificing Disturbing Mirth itself fires the manifest-dread trigger.
        Majik.Core.Primitives.Fx.Sacrifice(mirth);
        triggers.PendingCount.Should().Be(1,
            "sacrificing this enchantment surfaces the manifest-dread trigger (CR 603.6b).");
    }

    [Fact]
    public void SelfSacrificeEffect_ResolvesManifestDread()
    {
        // CR 701.59 — the trigger's effect runs real manifest dread for the
        // card's controller: top of Alice's library becomes a face-down 2/2
        // ManifestedCreature; the second-from-top goes to her graveyard.
        var mirth = DisturbingMirthFactory.Create(_alice);
        _alice.Zones.Battlefield.AddCard(mirth);
        mirth.SetZone(ZoneType.Battlefield);

        var topCard = new Creature("Top Card Creature", "{1}{G}", 3, 3);
        topCard.SetOwner(_alice);
        var secondCard = new Card("Second Card", "{R}");
        secondCard.SetOwner(_alice);
        _alice.Zones.Library.AddCard(topCard);
        _alice.Zones.Library.AddCard(secondCard);

        var libraryBefore = _alice.Zones.Library.GetCards().Count();
        var battlefieldBefore = _alice.Zones.Battlefield.GetCards().Count();

        var selfSac = mirth.Abilities.OfType<TriggeredAbility>()
            .Single(t => t.Condition is EventTriggerCondition<PermanentSacrificedEvent>);
        foreach (var e in selfSac.Effects) e.Execute();

        _alice.Zones.Library.GetCards().Count().Should().Be(libraryBefore - 2,
            "manifest dread looks at + consumes top 2 of library.");
        _alice.Zones.Graveyard.GetCards().Should().Contain(secondCard,
            "second-of-two looked-at card goes to graveyard.");
        _alice.Zones.Battlefield.GetCards().Count().Should().Be(battlefieldBefore + 1,
            "manifested wrapper joins the battlefield as a face-down 2/2.");

        var wrapper = _alice.Zones.Battlefield.GetCards()
            .OfType<Permanent>().Single(p => p.IsFaceDown);
        wrapper.IsFaceDown.Should().BeTrue();
        SeatCardView.RepresentedCard(wrapper).Should().BeSameAs(topCard);
    }

    private static TriggeredAbility EtbTrigger(Enchantment mirth) =>
        mirth.Abilities.OfType<TriggeredAbility>()
            .Single(t => t.Condition is EventTriggerCondition<CardMovedEvent>);
}
