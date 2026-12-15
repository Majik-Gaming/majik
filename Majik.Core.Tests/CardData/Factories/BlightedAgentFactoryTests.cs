using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Xunit;
using Majik.TestSupport;
using Creature = Majik.Core.Cards.Creature;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Unit tests for <see cref="BlightedAgentFactory"/>
/// (New Phyrexia, {1}{U}).
///
/// Creature — Phyrexian Human Rogue 1/1. Oracle text:
///   "Blighted Agent can't be blocked.
///    Infect"
///
/// Covers:
///   - Identity (name, cost, P/T, subtypes Phyrexian / Human / Rogue,
///     owner / controller).
///   - <see cref="NamedCardFactory"/> dispatch.
///   - Unblockable + Infect keyword markers attached on the shape-only
///     path (no continuous-effects service).
/// </summary>
[Trait("Color", "U")]
public class BlightedAgentFactoryTests
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;

    // -------------------------------------------------------------------------
    // Identity + dispatch
    // -------------------------------------------------------------------------

    [Fact]
    public void BlightedAgent_Identity()
    {
        var c = (Creature)_game.Game.CreateCard(_alice, "Blighted Agent");

        c.Name.Should().Be("Blighted Agent");
        c.ManaCost.Should().Be("{1}{U}");
        c.HasType(CardType.Creature).Should().BeTrue();
        c.HasType(CardType.Artifact).Should().BeFalse(
            "Blighted Agent is a plain Creature, not an Artifact Creature");
        c.HasSubtype(CardSubtype.Phyrexian).Should().BeTrue();
        c.HasSubtype(CardSubtype.Human).Should().BeTrue();
        c.HasSubtype(CardSubtype.Rogue).Should().BeTrue();
        c.BasePower.Should().Be(1);
        c.BaseToughness.Should().Be(1);
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);
    }
    // -------------------------------------------------------------------------
    // Keyword markers — Unblockable + Infect always attached
    // -------------------------------------------------------------------------

    [Fact]
    public void BlightedAgent_HasUnblockableAndInfectKeywordMarkers_ShapeOnly()
    {
        var c = BlightedAgentFactory.Create(_alice);

        var keywords = c.Abilities.OfType<KeywordAbility>().Select(k => k.Keyword).ToList();
        keywords.Should().Contain("Unblockable",
            "card-text marker for the static 'can't be blocked' rider");
        keywords.Should().Contain("Infect",
            "card-text marker for the Infect keyword (CR 702.90)");
    }
}
