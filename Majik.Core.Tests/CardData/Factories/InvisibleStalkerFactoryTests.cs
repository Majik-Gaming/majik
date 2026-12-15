using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Xunit;
using Creature = Majik.Core.Cards.Creature;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Unit tests for <see cref="InvisibleStalkerFactory"/>
/// (Innistrad, {1}{U}).
///
/// Creature — Human Rogue 1/1. Oracle text (verified against Scryfall):
///   "Hexproof (This creature can't be the target of spells or abilities
///    your opponents control.)
///    This creature can't be blocked."
///
/// Covers:
///   - Identity (name, cost, P/T, subtypes Human / Rogue, owner / controller).
///   - <see cref="NamedCardFactory"/> dispatch.
///   - Hexproof + Unblockable keyword markers attached on the shape-only
///     path (no continuous-effects service).
/// </summary>
[Trait("Color", "U")]
public class InvisibleStalkerFactoryTests
{
    private readonly Player _alice = new("Alice", 20);

    // -------------------------------------------------------------------------
    // Identity + dispatch
    // -------------------------------------------------------------------------

    [Fact]
    public void InvisibleStalker_Identity()
    {
        var c = InvisibleStalkerFactory.Create(_alice);

        c.Name.Should().Be("Invisible Stalker");
        c.ManaCost.Should().Be("{1}{U}");
        c.HasType(CardType.Creature).Should().BeTrue();
        c.HasType(CardType.Artifact).Should().BeFalse(
            "Invisible Stalker is a plain Creature, not an Artifact Creature");
        c.HasSubtype(CardSubtype.Human).Should().BeTrue();
        c.HasSubtype(CardSubtype.Rogue).Should().BeTrue();
        c.BasePower.Should().Be(1);
        c.BaseToughness.Should().Be(1);
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);
    }
    // -------------------------------------------------------------------------
    // Keyword markers — Hexproof + Unblockable always attached
    // -------------------------------------------------------------------------

    [Fact]
    public void InvisibleStalker_HasHexproofAndUnblockableKeywordMarkers_ShapeOnly()
    {
        var c = InvisibleStalkerFactory.Create(_alice);

        var keywords = c.Abilities.OfType<KeywordAbility>().Select(k => k.Keyword).ToList();
        keywords.Should().Contain("Hexproof",
            "card-text marker for the Hexproof keyword (CR 702.11) — read by " +
            "TargetLegality to reject opponents' targeting");
        keywords.Should().Contain("Unblockable",
            "card-text marker for the static 'can't be blocked' rider");
    }
}
