using FluentAssertions;
using Majik.Core.Definitions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Unit tests for Ramunap Excavator.
///
/// Card: Ramunap Excavator — Creature — Naga Cleric {1}{G}{G} 2/3
/// (Hour of Devastation). "You may play lands from your graveyard."
///
/// Covers:
///   - Identity (Creature, Naga Cleric, 2/3, {1}{G}{G}, owner/controller).
///   - <see cref="NamedCardFactory"/> dispatch.
///   - Static-ability marker and battlefield lifetime.
///   - The permission to play lands from the graveyard
///     (<see cref="PlayPermissions.Lands"/>).
/// </summary>
[Trait("Color", "G")]
public class RamunapExcavatorFactoryTests
{
    private readonly Player _alice = new("Alice", 20);

    // -----------------------------------------------------------------------
    // Identity + dispatch
    // -----------------------------------------------------------------------

    [Fact]
    public void Excavator_Identity()
    {
        var excavator = (Creature)NamedCardFactory.Create("Ramunap Excavator", _alice);

        excavator.Name.Should().Be("Ramunap Excavator");
        excavator.ManaCost.Should().Be("{2}{G}");
        excavator.HasType(CardType.Creature).Should().BeTrue();
        excavator.HasSubtype(CardSubtype.Snake).Should().BeTrue();
        excavator.HasSubtype(CardSubtype.Cleric).Should().BeTrue();
        excavator.Power.Should().Be(2);
        excavator.Toughness.Should().Be(3);
        excavator.Owner.Should().BeSameAs(_alice);
        excavator.Controller.Should().BeSameAs(_alice);
    }
    // -----------------------------------------------------------------------
    // Static-ability marker
    // -----------------------------------------------------------------------

    [Fact]
    public void Excavator_HasStaticAbility_WithGraveyardLandPermission()
    {
        var excavator = (Creature)NamedCardFactory.Create("Ramunap Excavator", _alice);

        var statics = excavator.Abilities.OfType<StandingZonePlayDef.Permission>().ToList();
        statics.Should().HaveCount(1);
        statics[0].Definition.Should().Be(new StandingZonePlayDef(ZoneType.Graveyard, StandingZoneAction.PlayLand));
    }

    // -----------------------------------------------------------------------
    // The permission: lands from your graveyard, while on the battlefield
    // -----------------------------------------------------------------------

    [Fact]
    public void Excavator_PermitsTheLandsOfItsControllersGraveyard_AndNothingElse()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Ramunap Excavator");
        var forest = game.Place(game.Alice, "Forest", ZoneType.Graveyard);
        game.Place(game.Alice, "Lightning Bolt", ZoneType.Graveyard);
        game.Place(game.Bob, "Swamp", ZoneType.Graveyard);

        Permitted(game).Should().Equal(forest);
        PlayPermissions.Lands(game.Bob, game.Players, game.Bob).Should().BeEmpty("the permission says \"your\"");
    }

    [Fact]
    public void Excavator_PermitsNothingBeforeItEntersOrAfterItLeaves()
    {
        using var game = new TestGame();
        var source = game.Place(game.Alice, "Ramunap Excavator", ZoneType.Hand);
        game.Place(game.Alice, "Forest", ZoneType.Graveyard);
        Permitted(game).Should().BeEmpty();

        game.Services.Zones.MoveCardTo(source, ZoneType.Battlefield);
        Permitted(game).Should().HaveCount(1);

        game.Services.Zones.MoveCardTo(source, ZoneType.Graveyard);
        Permitted(game).Should().BeEmpty();
    }

    private static IReadOnlyList<ICard> Permitted(TestGame game) =>
        PlayPermissions.Lands(game.Alice, game.Players, game.Alice).ToList();
}
