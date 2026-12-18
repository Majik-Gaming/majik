using System;
using System.Linq;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Unit tests for <see cref="StarCompassFactory"/>.
///
/// Star Compass — Artifact {2}.
///   "This artifact enters tapped.
///    {T}: Add one mana of any color that a basic land you control could
///    produce."
///
/// Covers:
/// - Card identity (Artifact, mana cost {2}).
/// - NamedCardFactory dispatch.
/// - Per-colour mana-ability shape (five WUBRG slots; CR 305.6 maps basic
///   subtypes → colours).
/// - Conditional activation: a colour slot is only active while the
///   controller controls a basic land of the matching subtype.
/// </summary>
public sealed class StarCompassTests : IDisposable
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;

    public void Dispose() => _game.Dispose();

    // --------------------------------------------------------------
    // Card identity + dispatch
    // --------------------------------------------------------------

    [Fact]
    public void StarCompass_IsArtifact_TwoCost()
    {
        var compass = StarCompassFactory.Create(_alice);

        compass.Name.Should().Be("Star Compass");
        compass.HasType(CardType.Artifact).Should().BeTrue();
        compass.ManaCost.Should().Be("{2}");
        compass.Owner.Should().BeSameAs(_alice);
        compass.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void NamedCardFactory_Dispatches_StarCompass()
    {
        var card = NamedCardFactory.Create("Star Compass", _alice);

        card.Should().BeOfType<Artifact>();
        card.Name.Should().Be("Star Compass");
        card.HasType(CardType.Artifact).Should().BeTrue();
        card.ManaCost.Should().Be("{2}");
    }

    // --------------------------------------------------------------
    // Ability shape — five colour-specific mana abilities (WUBRG).
    // --------------------------------------------------------------

    [Fact]
    public void StarCompass_HasFiveManaAbilities_OnePerColor()
    {
        var compass = StarCompassFactory.Create(_alice);

        var manaAbilities = compass.Abilities.OfType<ManaAbility>().ToList();
        // Five that each produce exactly one coloured pip, and the one for an empty set (CR 106.5).
        manaAbilities.Should().HaveCount(6);
        manaAbilities.Count(ma => ma.ManaGenerated.TotalValue == 1).Should().Be(5);
        manaAbilities.Should().ContainSingle(ma => ma.ManaGenerated.IsZero);
    }

    // --------------------------------------------------------------
    // Conditional activation — CR 305.6 / "could produce".
    // --------------------------------------------------------------

    [Fact]
    public void NoBasicLands_NoColorIsActivatable()
    {
        var compass = StarCompassFactory.Create(_alice);
        _game.Place(_alice, compass);

        compass.Abilities.OfType<ManaAbility>().Where(ma => ma.CanActivate())
            .Should().ContainSingle("no basic land you control can produce any colour")
            .Which.ManaGenerated.IsZero.Should().BeTrue();
    }

    [Fact]
    public void ControlAForest_OnlyGreenIsActivatable()
    {
        var compass = StarCompassFactory.Create(_alice);
        _game.Place(_alice, compass);

        var forest = new Land("Forest", supertypes: [CardSupertype.Basic], subtypes: new[] { CardSubtype.Forest });
        _game.Place(_alice, forest);

        var green = StarCompassFactory.AbilityForColor(compass, "G");
        green.CanActivate().Should().BeTrue("a Forest you control produces green");

        foreach (var pip in new[] { "W", "U", "B", "R" })
        {
            StarCompassFactory.AbilityForColor(compass, pip)
                .CanActivate().Should().BeFalse(
                    $"no basic land you control produces {pip}");
        }
    }

    [Fact]
    public void TappedCompass_CannotActivate_EvenWithMatchingBasic()
    {
        var compass = StarCompassFactory.Create(_alice);
        _game.Place(_alice, compass);
        compass.Tap();

        var island = new Land("Island", supertypes: [CardSupertype.Basic], subtypes: new[] { CardSubtype.Island });
        _game.Place(_alice, island);

        StarCompassFactory.AbilityForColor(compass, "U")
            .CanActivate().Should().BeFalse("Star Compass is tapped");
    }

    [Fact]
    public void ActivateGreen_AddsGreenMana()
    {
        var compass = StarCompassFactory.Create(_alice);
        _game.Place(_alice, compass);

        var forest = new Land("Forest", supertypes: [CardSupertype.Basic], subtypes: new[] { CardSubtype.Forest });
        _game.Place(_alice, forest);

        var green = StarCompassFactory.AbilityForColor(compass, "G");
        var produced = green.Activate();

        produced.TotalValue.Should().Be(1);
        compass.IsTapped.Should().BeTrue("activating taps Star Compass (CR 605.1)");
    }
}
