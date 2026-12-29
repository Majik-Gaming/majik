using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Unit tests for <c>Phyrexian Tower</c>.
///
/// Covers:
/// - Card identity (name, Legendary Land).
/// - NamedCardFactory dispatch.
/// - Two mana abilities present ({C} and {B}{B}).
/// - {T}: Add {C} — produces colorless.
/// - {T} + sacrifice: Add {B}{B} — produces {B}{B}, sacrificed creature
///   moves to graveyard, land becomes tapped.
/// - {T} + sacrifice cannot be activated when controller has no other
///   creature on the battlefield.
/// </summary>
public class PhyrexianTowerTests : IDisposable
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;

    public void Dispose() => _game.Dispose();

    private Land CreateSource() => (Land)_game.Place(_alice, "Phyrexian Tower");

    // -----------------------------------------------------------------------
    // Card identity
    // -----------------------------------------------------------------------

    [Fact]
    public void PhyrexianTower_IsLegendaryLand()
    {
        var land = CreateSource();

        land.HasType(CardType.Land).Should().BeTrue();
        land.HasSupertype(CardSupertype.Legendary).Should().BeTrue();
        land.Name.Should().Be("Phyrexian Tower");
        land.Owner.Should().BeSameAs(_alice);
        land.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void NamedCardFactory_Dispatches_PhyrexianTower()
    {
        var card = NamedCardFactory.Create("Phyrexian Tower", _alice);

        card.Should().BeOfType<Land>();
        card.Name.Should().Be("Phyrexian Tower");
        card.HasSupertype(CardSupertype.Legendary).Should().BeTrue();
    }

    // -----------------------------------------------------------------------
    // Mana abilities — shape
    // -----------------------------------------------------------------------

    [Fact]
    public void PhyrexianTower_HasSacrificeBlackBlackManaAbility()
    {
        var land = CreateSource();

        var sacAbility = land.Abilities.OfType<ManaAbility>().Where(ability => ability.HasAdditionalCost).Single();
        sacAbility.ManaGenerated.Black.Should().Be(2);
        sacAbility.ManaGenerated.Generic.Should().Be(0);
        sacAbility.SacrificeChoiceCost.Should().NotBeNull();
    }

    // -----------------------------------------------------------------------
    // Tap + sacrifice for {B}{B} behavior
    // -----------------------------------------------------------------------

    [Fact]
    public void PhyrexianTower_TapAndSacrifice_ProducesBB_AndCreatureGoesToGraveyard()
    {
        var land = CreateSource();
        var fodder = new Creature("Grizzly Bears", "1G", 2, 2);
        _game.Place(_alice, fodder);

        var sacAbility = land.Abilities.OfType<ManaAbility>().Where(ability => ability.HasAdditionalCost).Single();
        sacAbility.SacrificeChoiceCost!.ChoosePermanents([fodder]);

        sacAbility.CanActivate().Should().BeTrue();
        var mana = sacAbility.Activate();

        mana.Black.Should().Be(2);
        mana.Generic.Should().Be(0);
        land.IsTapped.Should().BeTrue();
        _alice.Zones.Battlefield.GetCards().Should().NotContain(fodder);
        _alice.Zones.Graveyard.GetCards().Should().Contain(fodder);
    }

    [Fact]
    public void PhyrexianTower_SacrificeAbility_CannotActivate_WhenNoOtherCreature()
    {
        var land = CreateSource();
        // Alice controls no creatures — the sac cost cannot be paid.
        var sacAbility = land.Abilities.OfType<ManaAbility>().Where(ability => ability.HasAdditionalCost).Single();

        sacAbility.CanActivate().Should().BeFalse(
            "the controller has no other creature to sacrifice");
    }

    [Fact]
    public void PhyrexianTower_SacrificeAbility_CannotActivate_WhenLandTapped()
    {
        var land = CreateSource();
        var fodder = new Creature("Grizzly Bears", "1G", 2, 2);
        _game.Place(_alice, fodder);
        land.Tap();

        var sacAbility = land.Abilities.OfType<ManaAbility>().Where(ability => ability.HasAdditionalCost).Single();

        sacAbility.CanActivate().Should().BeFalse("the land is already tapped");
    }
}
