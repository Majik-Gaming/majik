using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Tests for Courser of Kruphix (Born of the Gods, {1}{G}{G}).
///
/// Card: Courser of Kruphix — Enchantment Creature — Centaur 2/4.
///   "Play with the top card of your library revealed.
///    You may play lands from the top of your library.
///    Landfall — Whenever a land you control enters, you gain 1 life."
///
/// Covers identity + dispatch, the description riders, the battlefield-gated
/// play-lands-from-top + reveal grant (CR 601.3e / CR 305.6 / CR 401.5)
/// registered/revoked via the bus lifecycle, the land-from-top play advancing
/// the revealed top, the landfall +1 life trigger, and the nonland-top
/// non-playability.
/// </summary>
[Trait("Color", "G")]
public class CourserOfKruphixFactoryTests
{
    private readonly Player _alice = new("Alice", 20);
    private static Land NewLand(Player owner, string name = "Forest")
    {
        var land = new Land(name, subtypes: new[] { CardSubtype.Forest });
        land.SetOwner(owner);
        return land;
    }

    [Fact]
    public void Courser_Identity_EnchantmentCreatureCentaur_2_4_At1GG()
    {
        var courser = (Creature)NamedCardFactory.Create("Courser of Kruphix", _alice);

        courser.Name.Should().Be("Courser of Kruphix");
        courser.ManaCost.Should().Be("{1}{G}{G}");
        courser.HasType(CardType.Creature).Should().BeTrue();
        courser.HasType(CardType.Enchantment).Should().BeTrue();
        courser.HasSubtype(CardSubtype.Centaur).Should().BeTrue();
        courser.BasePower.Should().Be(2);
        courser.BaseToughness.Should().Be(4);
        courser.Owner.Should().BeSameAs(_alice);
        courser.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void NamedCardFactory_Dispatches_Courser()
    {
        var card = NamedCardFactory.Create("Courser of Kruphix", _alice);

        card.Should().BeOfType<Creature>();
        card.Name.Should().Be("Courser of Kruphix");
        card.HasType(CardType.Enchantment).Should().BeTrue();
        card.HasSubtype(CardSubtype.Centaur).Should().BeTrue();
    }

    [Fact]
    public void Courser_HasRiders_RevealTop_PlayLands_Landfall()
    {
        var courser = (Creature)NamedCardFactory.Create("Courser of Kruphix", _alice);

        courser.Abilities.OfType<LibraryTopLookDef.Permission>().Should().ContainSingle(a => a.Public);
        courser.Abilities.OfType<StandingZonePlayDef.Permission>().Should().ContainSingle();

        courser.Abilities.OfType<TriggeredAbility>().Should().ContainSingle(
            "the landfall lifegain is the single triggered ability");
    }

    // -----------------------------------------------------------------------
    // Battlefield-gated play-from-top + reveal grant
    // -----------------------------------------------------------------------

    [Fact]
    public void Courser_OnBattlefield_TopLand_IsPlayableAndRevealed()
    {
        using var game = new TestGame();
        var alice = game.Alice;
        var zones = game.Services.Zones;
        var courser = game.Place(alice, "Courser of Kruphix", ZoneType.Hand);

        // Top of Alice's library is a land.
        var forest = NewLand(alice);
        alice.Zones.Library.AddCard(forest);
        forest.SetZone(ZoneType.Library);

        // Before Courser is on the battlefield: no permission.
        LibraryTopPlayPermissions.MayPlayTopCard(alice, forest).Should().BeFalse();

        // Courser enters the battlefield (via the bus so the lifecycle re-syncs).
        zones.MoveCardTo(courser, ZoneType.Battlefield);

        LibraryTopPlayPermissions.MayPlayTopCard(alice, forest).Should().BeTrue(
            "Courser grants 'may play lands from the top of your library'");
        LibraryTopPlayPermissions.IsTopRevealed(alice).Should().BeTrue(
            "Courser plays with the top card revealed (CR 401.5)");
        LibraryTopPlayPermissions.PlayableLandFromTop(alice).Should().BeSameAs(forest);
    }

    [Fact]
    public void Courser_OnBattlefield_TopNonLand_NotPlayable()
    {
        using var game = new TestGame();
        var alice = game.Alice;
        var zones = game.Services.Zones;
        var courser = game.Place(alice, "Courser of Kruphix", ZoneType.Hand);

        var bolt = new Instant("Lightning Bolt", "{R}");
        bolt.SetOwner(alice);
        alice.Zones.Library.AddCard(bolt);
        bolt.SetZone(ZoneType.Library);

        zones.MoveCardTo(courser, ZoneType.Battlefield);

        LibraryTopPlayPermissions.MayPlayTopCard(alice, bolt).Should().BeFalse(
            "Courser only lets you play LANDS from the top, not a nonland");
        LibraryTopPlayPermissions.PlayableLandFromTop(alice).Should().BeNull();
        // But the top is still revealed.
        LibraryTopPlayPermissions.IsTopRevealed(alice).Should().BeTrue();
    }

    [Fact]
    public void Courser_LeavesBattlefield_PermissionRevoked()
    {
        using var game = new TestGame();
        var alice = game.Alice;
        var zones = game.Services.Zones;
        var courser = game.Place(alice, "Courser of Kruphix", ZoneType.Hand);

        var forest = NewLand(alice);
        alice.Zones.Library.AddCard(forest);
        forest.SetZone(ZoneType.Library);

        zones.MoveCardTo(courser, ZoneType.Battlefield);
        LibraryTopPlayPermissions.MayPlayTopCard(alice, forest).Should().BeTrue();

        // Courser dies / leaves — grant revoked (CR 603.6e).
        zones.MoveCardTo(courser, ZoneType.Graveyard, controller: alice);

        LibraryTopPlayPermissions.MayPlayTopCard(alice, forest).Should().BeFalse(
            "the grant ends when Courser leaves the battlefield");
        LibraryTopPlayPermissions.IsTopRevealed(alice).Should().BeFalse();
    }

    // -----------------------------------------------------------------------
    // Playing the top land: advances the revealed top + landfall +1 life
    // -----------------------------------------------------------------------

    [Fact]
    public async Task Courser_PlayTopLand_AdvancesRevealedTop_AndGainsOneLife()
    {
        using var game = new TestGame();
        var alice = game.Alice;
        var zones = game.Services.Zones;
        var triggers = game.Services.Triggers;
        var courser = game.Place(alice, "Courser of Kruphix", ZoneType.Hand);
        zones.MoveCardTo(courser, ZoneType.Battlefield);

        // Library top is a land; a second card sits beneath it.
        var topForest = NewLand(alice, "Forest");
        var nextCard = new Instant("Opt", "{U}");
        nextCard.SetOwner(alice);
        alice.Zones.Library.AddCard(topForest);   // top
        topForest.SetZone(ZoneType.Library);
        alice.Zones.Library.AddCard(nextCard);    // second
        nextCard.SetZone(ZoneType.Library);

        // The top land is the legal land-from-top play this turn.
        LibraryTopPlayPermissions.PlayableLandFromTop(alice).Should().BeSameAs(topForest);

        var lifeBefore = alice.LifeTotal;

        // Play the top land — it is played from the library (the land-play path
        // moves a land from whatever zone it occupies). CR 601.3e.
        zones.MoveCardTo(topForest, ZoneType.Battlefield, controller: alice);

        // Landfall queued — resolve it for +1 life (CR 614).
        triggers.PendingCount.Should().Be(1, "landfall fires when the land enters");
        await game.ResolveAsync();

        alice.LifeTotal.Should().Be(lifeBefore + 1,
            "Courser's landfall gains 1 life");

        // The played land left the library; the next card is now the revealed top.
        alice.Zones.Library.GetCards().Should().NotContain(topForest);
        SeatCardView.Of(game.Bob, nextCard).MayKnowFace.Should().BeTrue();
        topForest.Zone.Should().Be(ZoneType.Battlefield);
    }

    [Fact]
    public void Courser_Landfall_DoesNotFireForOpponentLand()
    {
        using var game = new TestGame();
        var alice = game.Alice;
        var zones = game.Services.Zones;
        var courser = game.Place(alice, "Courser of Kruphix", ZoneType.Hand);
        zones.MoveCardTo(courser, ZoneType.Battlefield);

        var swamp = game.Place(game.Bob, "Swamp", ZoneType.Hand);
        zones.MoveCardTo(swamp, ZoneType.Battlefield);

        game.Services.Triggers.PendingCount.Should().Be(0,
            "Courser's landfall only triggers on a land YOU control entering");
    }
}
