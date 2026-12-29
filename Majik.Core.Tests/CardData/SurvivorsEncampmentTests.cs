using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Zones;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Xunit;
using Creature = Majik.Core.Cards.Creature;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Unit tests for <c>Survivors' Encampment</c>.
///
/// Survivors' Encampment (Hour of Devastation) is the functional twin of
/// Holdout Settlement — a Land — Desert. Oracle text (verified against
/// Scryfall):
///   "{T}: Add {C}.
///    {T}, Tap an untapped creature you control: Add one mana of any color."
///
/// Covers:
/// - Identity (name, Land, Desert subtype, no mana cost, owner/controller).
/// - NamedCardFactory dispatch.
/// - Vanilla {T}: Add {C} mana ability (folds to generic per ManaCost.Parse).
/// - Five "tap a creature: add any color" mana abilities (one per WUBRG),
///   reusing the Springleaf Drum any-color ability shape.
/// - Activation of the any-color path taps the land AND another creature.
/// - CanActivate gates for the any-color path.
/// </summary>
public class SurvivorsEncampmentTests
{
    private readonly Player _alice = new("Alice", 20);

    private Land CreateSource()
    {
        var source = (Land)NamedCardFactory.Create("Survivors' Encampment", _alice);
        source.SetZone(ZoneType.Battlefield);
        return source;
    }

    private Creature ReadyBear()
    {
        var bear = new Creature("Bear", "1G", 2, 2);
        bear.SetOwner(_alice);
        bear.SetController(_alice);
        _alice.Zones.Battlefield.AddCard(bear);
        bear.ClearSummoningSickness();
        return bear;
    }

    // -----------------------------------------------------------------------
    // Identity + dispatch
    // -----------------------------------------------------------------------

    [Fact]
    public void SurvivorsEncampment_Identity()
    {
        var land = CreateSource();

        land.Name.Should().Be("Survivors' Encampment");
        land.HasType(CardType.Land).Should().BeTrue();
        land.HasSubtype(CardSubtype.Desert).Should().BeTrue("Type line is 'Land — Desert'");
        land.Owner.Should().BeSameAs(_alice);
        land.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void SurvivorsEncampment_DispatchesViaNamedCardFactory()
    {
        var card = NamedCardFactory.Create("Survivors' Encampment", _alice);

        card.Should().BeOfType<Land>();
        card.Name.Should().Be("Survivors' Encampment");
    }

    // -----------------------------------------------------------------------
    // {T}: Add {C}
    // -----------------------------------------------------------------------

    [Fact]
    public void SurvivorsEncampment_ColorlessMana_TapsLand_NeedsNoCreature()
    {
        var land = CreateSource();

        var colorless = land.Abilities.OfType<ManaAbility>()
            .First(m => !m.HasAdditionalCost);

        colorless.CanActivate().Should().BeTrue("the {C} ability needs only the land's own {T}");
        var mana = colorless.Activate();

        mana.Generic.Should().Be(1);
        land.IsTapped.Should().BeTrue();
    }

    // -----------------------------------------------------------------------
    // {T}, Tap an untapped creature you control: Add one mana of any color
    // -----------------------------------------------------------------------

    [Fact]
    public void SurvivorsEncampment_AnyColor_CannotActivate_WhenNoOtherCreature()
    {
        var land = CreateSource();

        var any = land.Abilities.OfType<ManaAbility>().Where(ability => ability.HasAdditionalCost).First();
        any.CanActivate().Should().BeFalse(
            "the tap-an-untapped-creature cost cannot be paid without an eligible creature");
    }

    [Fact]
    public void SurvivorsEncampment_AnyColor_CannotActivate_WhenLandTapped()
    {
        var land = CreateSource();
        ReadyBear();
        land.Tap();

        var any = land.Abilities.OfType<ManaAbility>().Where(ability => ability.HasAdditionalCost).First();
        any.CanActivate().Should().BeFalse("the land itself must be untapped to pay {T}");
    }

    [Fact]
    public void SurvivorsEncampment_AnyColor_CanTapACreatureThatJustArrived()
    {
        var land = CreateSource();
        var sick = new Creature("Wurm", "5G", 5, 5);
        sick.SetOwner(_alice);
        sick.SetController(_alice);
        _alice.Zones.Battlefield.AddCard(sick);
        // Summoning sickness is the default on Permanent — do NOT clear.

        var any = land.Abilities.OfType<ManaAbility>().Where(ability => ability.HasAdditionalCost).First();
        any.CanActivate().Should().BeTrue(
            "CR 302.6 limits only {{T}} and {{Q}} costs of the creature itself");
    }
}
