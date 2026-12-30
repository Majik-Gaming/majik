using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Xunit;
using Majik.TestSupport;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Tests for Smuggler's Copter (Kaladesh, {2}, Artifact — Vehicle 3/3).
///
/// Covers:
///   - Identity (Artifact + Creature, Vehicle subtype, 3/3, {2}, owner/controller).
///   - NamedCardFactory dispatches via the [CardName] generator.
///   - Flying keyword marker is attached.
/// Crew and the attack and block triggers are covered by the API combat games.
/// </summary>
public class SmugglersCopterTests
{
    [Fact]
    public void SmugglersCopter_Identity()
    {
        using var game = new TestGame();
        var c = Assert.IsType<Artifact>(NamedCardFactory.Create("Smuggler's Copter", game.Alice));

        c.Name.Should().Be("Smuggler's Copter");
        c.HasType(CardType.Artifact).Should().BeTrue(
            "Smuggler's Copter is an Artifact (Vehicle)");
        c.HasType(CardType.Creature).Should().BeFalse(
            "CR 301.7: a Vehicle is not a creature until it is crewed");
        c.HasSubtype(CardSubtype.Vehicle).Should().BeTrue();
        c.PrintedPowerToughness.Should().Be((3, 3));
        c.ManaCost.Should().Be("{2}");
        c.Owner.Should().BeSameAs(game.Alice);
        c.Controller.Should().BeSameAs(game.Alice);
    }

    [Fact]
    public void SmugglersCopter_HasFlyingKeyword()
    {
        using var game = new TestGame();
        var c = Assert.IsType<Artifact>(NamedCardFactory.Create("Smuggler's Copter", game.Alice));

        c.Abilities.OfType<KeywordAbility>()
            .Should().ContainSingle(k => k.Keyword == "Flying",
                "CR 702.9 — Flying keyword marker present for CombatAbilities.HasFlying");
    }

}
