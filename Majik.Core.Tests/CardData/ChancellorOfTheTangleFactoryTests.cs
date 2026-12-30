using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Xunit;
using Majik.TestSupport;

namespace Majik.Core.Tests.CardData;

/// <summary>
/// Unit tests for <see cref="ChancellorOfTheTangleFactory"/> (New Phyrexia,
/// {4}{G}{G}{G}).
///
/// Creature — Phyrexian Beast 6/7. Oracle text:
///   "You may reveal this card from your opening hand. If you do, at the
///    beginning of your first main phase of the game, add {G}."
///   "Vigilance, reach"
///
/// The reveal and its {G} are played in OpeningHandActionsInAGameTests.
/// </summary>
public class ChancellorOfTheTangleFactoryTests
{
    private readonly TestGame _game = new();
    private Player _alice => _game.Alice;
    private Player _bob => _game.Bob;

    // -----------------------------------------------------------------------
    // Identity
    // -----------------------------------------------------------------------

    [Fact]
    public void Chancellor_Identity()
    {
        var chancellor = (Creature)_game.Game.CreateCard(_alice, "Chancellor of the Tangle");

        chancellor.Name.Should().Be("Chancellor of the Tangle");
        chancellor.ManaCost.Should().Be("{4}{G}{G}{G}");
        chancellor.HasType(CardType.Creature).Should().BeTrue();
        chancellor.HasSupertype(CardSupertype.Legendary).Should().BeFalse();
        chancellor.HasSubtype(CardSubtype.Phyrexian).Should().BeTrue();
        chancellor.HasSubtype(CardSubtype.Beast).Should().BeTrue();
        chancellor.BasePower.Should().Be(6);
        chancellor.BaseToughness.Should().Be(7);
        chancellor.Owner.Should().BeSameAs(_alice);
        chancellor.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void Chancellor_IsGreen()
    {
        // CR 105.1 — {G} pip makes the card green.
        var chancellor = (Creature)_game.Game.CreateCard(_alice, "Chancellor of the Tangle");
        CardColors.GetColors(chancellor).Should().Contain(ManaColor.Green,
            "{4}{G}{G}{G} has three green pips — card is green");
    }

    [Fact]
    public void Chancellor_ManaValue_Is7()
    {
        // CR 202.3 — {4}{G}{G}{G} = 4 + 3 = MV 7.
        var chancellor = (Creature)_game.Game.CreateCard(_alice, "Chancellor of the Tangle");
        ManaCost.Parse(chancellor.ManaCost).TotalValue.Should().Be(7);
    }

    [Fact]
    public void Chancellor_DispatchesViaNamedCardFactory()
    {
        var card = NamedCardFactory.Create("Chancellor of the Tangle", _alice);

        card.Should().BeOfType<Creature>();
        card.Name.Should().Be("Chancellor of the Tangle");
        card.HasSubtype(CardSubtype.Phyrexian).Should().BeTrue();
        card.HasSubtype(CardSubtype.Beast).Should().BeTrue();
        ((Creature)card).BasePower.Should().Be(6);
        ((Creature)card).BaseToughness.Should().Be(7);
        card.ManaCost.Should().Be("{4}{G}{G}{G}");
    }

    // -----------------------------------------------------------------------
    // Keyword markers
    // -----------------------------------------------------------------------

    [Fact]
    public void Chancellor_HasARevealFromTheOpeningHand()
    {
        var chancellor = (Creature)_game.Game.CreateCard(_alice, "Chancellor of the Tangle");

        chancellor.Abilities.OfType<OpeningHandAbility>().Should().ContainSingle()
            .Which.Action.Effect.Should().NotBeNull();
    }

    [Fact]
    public void Chancellor_CarriesVigilanceMarker()
    {
        var chancellor = (Creature)_game.Game.CreateCard(_alice, "Chancellor of the Tangle");

        chancellor.Abilities.OfType<KeywordAbility>()
            .Should().Contain(k => k.Keyword == "Vigilance",
                "CR 702.20 — Vigilance prevents tapping on attack");
    }

    [Fact]
    public void Chancellor_CarriesReachMarker()
    {
        var chancellor = (Creature)_game.Game.CreateCard(_alice, "Chancellor of the Tangle");

        chancellor.Abilities.OfType<KeywordAbility>()
            .Should().Contain(k => k.Keyword == "Reach",
                "CR 702.17 — Reach allows blocking flying creatures");
    }

}
