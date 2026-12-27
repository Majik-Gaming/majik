using FluentAssertions;
using Majik.Core.Definitions;
using Majik.Core.Rules;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Zones;
using Xunit;
using Majik.TestSupport;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>Augur's characteristics, standing abilities, visibility and coven.</summary>
public class AugurOfAutumnFactoryTests
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;

    private static Creature MakeCreature(Player owner, string name, int power)
    {
        var c = new Creature(name, "{G}", power, power, subtypes: new[] { CardSubtype.Druid });
        c.SetOwner(owner);
        c.SetController(owner);
        return c;
    }

    [Fact]
    public void AugurOfAutumn_Is_HumanDruidCreature_2_3_AtCost1GG()
    {
        var augur = (Creature)_game.Game.CreateCard(_alice, "Augur of Autumn");

        augur.Name.Should().Be("Augur of Autumn");
        augur.ManaCost.Should().Be("{1}{G}{G}");
        augur.HasType(CardType.Creature).Should().BeTrue();
        augur.HasSubtype(CardSubtype.Human).Should().BeTrue();
        augur.HasSubtype(CardSubtype.Druid).Should().BeTrue();
        augur.BasePower.Should().Be(2);
        augur.BaseToughness.Should().Be(3);
        augur.Owner.Should().BeSameAs(_alice);
        augur.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void NamedCardFactory_Dispatches_AugurOfAutumn()
    {
        var card = NamedCardFactory.Create("Augur of Autumn", _alice);

        card.Should().BeOfType<Creature>();
        card.Name.Should().Be("Augur of Autumn");
        card.HasSubtype(CardSubtype.Human).Should().BeTrue();
        card.HasSubtype(CardSubtype.Druid).Should().BeTrue();
        ((Creature)card).BasePower.Should().Be(2);
        ((Creature)card).BaseToughness.Should().Be(3);
        card.Abilities.OfType<FrameBuildContext.StaticAbility>().Should().HaveCount(3);
    }

    [Fact]
    public void AugurOfAutumn_HasThree_StaticAbilities()
    {
        var augur = (Creature)_game.Game.CreateCard(_alice, "Augur of Autumn");

        augur.Abilities.OfType<LibraryTopLookDef.Permission>().Should().ContainSingle();
        augur.Abilities.OfType<StandingZonePlayDef.Permission>().Select(a => a.Definition.Action)
            .Should().BeEquivalentTo([StandingZoneAction.PlayLand, StandingZoneAction.Cast]);
    }

    [Fact]
    public void LookAtTopOfLibrary_EmptyLibrary_ReturnsNull()
    {
        var alice = _game.Alice;
        _game.Place(alice, "Augur of Autumn");
        alice.Zones.Library.CardsView.Should().BeEmpty();
    }

    [Fact]
    public void LookAtTopOfLibrary_ReturnsFirstCardInLibrary()
    {
        var alice = _game.Alice;

        var forest = new Card("Forest", "");
        forest.SetOwner(alice);
        _game.Place(alice, forest, ZoneType.Library);

        var bait = new Card("Random Card", "");
        bait.SetOwner(alice);
        _game.Place(alice, bait, ZoneType.Library);

        _game.Place(alice, "Augur of Autumn");
        SeatCardView.Of(alice, forest).MayKnowFace.Should().BeTrue();
        SeatCardView.Of(alice, bait).MayKnowFace.Should().BeFalse();
    }

    [Fact]
    public void HasCoven_TrueWith_ThreeCreatures_DifferentPowers()
    {
        var alice = _game.Alice;

        foreach (var (name, pow) in new[] { ("A", 1), ("B", 2), ("C", 3) })
        {
            var c = MakeCreature(alice, name, pow);
            _game.Place(alice, c);
        }

        Coven.Holds(alice).Should().BeTrue(
            "three creatures with distinct powers satisfy Coven");
    }

    [Fact]
    public void HasCoven_FalseWith_ThreeCreatures_SomeSharedPowers()
    {
        var alice = _game.Alice;

        // Three creatures but only two distinct powers (2, 2, 5).
        foreach (var (name, pow) in new[] { ("A", 2), ("B", 2), ("C", 5) })
        {
            var c = MakeCreature(alice, name, pow);
            _game.Place(alice, c);
        }

        Coven.Holds(alice).Should().BeFalse(
            "Coven needs three or more DIFFERENT powers, not just three creatures");
    }

    [Fact]
    public void HasCoven_FalseWith_TwoCreatures()
    {
        var alice = _game.Alice;

        foreach (var (name, pow) in new[] { ("A", 1), ("B", 4) })
        {
            var c = MakeCreature(alice, name, pow);
            _game.Place(alice, c);
        }

        Coven.Holds(alice).Should().BeFalse(
            "fewer than three creatures cannot satisfy Coven");
    }

    [Fact]
    public void HasCoven_FalseWith_NoCreatures()
    {
        var alice = _game.Alice;
        Coven.Holds(alice).Should().BeFalse();
    }

    // ------------------------------------------------------------------
    // CR 601.3e — Coven clause: "you may cast creature spells from the top of
    // your library" while you control three or more creatures with different
    // powers. The bus-aware build registers a Creatures grant gated by the
    // Coven condition (re-evaluated on every zone move).
    // ------------------------------------------------------------------

    [Fact]
    public void Coven_Active_TopCreature_IsCastableFromTop()
    {
        var bus = _game.Services.EventBus;
        var alice = _game.Alice;

        var augur = (Creature)_game.Game.CreateCard(alice, "Augur of Autumn");
        _game.Place(alice, augur);
        bus.Publish(new Majik.Core.Events.CardMovedEvent(augur, ZoneType.Hand, ZoneType.Battlefield));

        // No Coven yet — a top creature is NOT castable.
        var topCreature = new Creature("Hill Giant", "{3}{R}", 3, 3);
        topCreature.SetOwner(alice);
        _game.Place(alice, topCreature, ZoneType.Library);
        Majik.Core.Rules.LibraryTopPlayPermissions.MayCastTopCard(alice, topCreature)
            .Should().BeFalse("Coven is not yet active");

        // Establish Coven: three creatures with different powers (Augur=2,
        // plus a 4 and a 5).
        foreach (var (name, pow) in new[] { ("Four", 4), ("Five", 5) })
        {
            var c = MakeCreature(alice, name, pow);
            _game.Place(alice, c);
            bus.Publish(new Majik.Core.Events.CardMovedEvent(c, ZoneType.Hand, ZoneType.Battlefield));
        }

        Coven.Holds(alice).Should().BeTrue();
        Majik.Core.Rules.LibraryTopPlayPermissions.MayCastTopCard(alice, topCreature)
            .Should().BeTrue("with Coven active, the top creature is castable from the top");

        // A land is never cast (CR 601.1) even under the Coven creature grant.
        var land = new Land("Forest", subtypes: new[] { CardSubtype.Forest });
        land.SetOwner(alice);
        Majik.Core.Rules.LibraryTopPlayPermissions.MayCastTopCard(alice, land)
            .Should().BeFalse("a land is played, not cast");
    }
}
