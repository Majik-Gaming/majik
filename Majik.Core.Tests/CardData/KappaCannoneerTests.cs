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

/// <summary>Printed characteristics and keyword wiring. TriggeredCombatRestrictionInAGameTests
/// covers the entry predicate, counters and block legality through resolution.</summary>
public class KappaCannoneerTests
{
    private readonly Player _alice = new("Alice", 20);

    [Fact]
    public void KappaCannoneer_Identity()
    {
        var kappa = KappaCannoneerFactory.Create(_alice);

        kappa.Name.Should().Be("Kappa Cannoneer");
        kappa.ManaCost.Should().Be("{5}{U}");
        kappa.HasType(CardType.Creature).Should().BeTrue();
        kappa.HasType(CardType.Artifact).Should().BeTrue(
            "Kappa Cannoneer is an Artifact Creature (CR 301.1 / 302.1)");
        kappa.HasSubtype(CardSubtype.Turtle).Should().BeTrue();
        kappa.HasSubtype(CardSubtype.Warrior).Should().BeTrue();
        kappa.BasePower.Should().Be(4);
        kappa.BaseToughness.Should().Be(4);
        kappa.Owner.Should().BeSameAs(_alice);
        kappa.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void KappaCannoneer_DispatchesViaNamedCardFactory()
    {
        var card = NamedCardFactory.Create("Kappa Cannoneer", _alice);

        card.Should().BeOfType<Creature>();
        card.Name.Should().Be("Kappa Cannoneer");
        card.HasType(CardType.Artifact).Should().BeTrue();
        card.HasType(CardType.Creature).Should().BeTrue();
        card.HasSubtype(CardSubtype.Turtle).Should().BeTrue();
        card.HasSubtype(CardSubtype.Warrior).Should().BeTrue();
        ((Creature)card).BasePower.Should().Be(4);
        ((Creature)card).BaseToughness.Should().Be(4);

        card.Abilities.OfType<TriggeredAbility>().Should().HaveCount(2,
            "artifact-ETB trigger + Ward {4} trigger");
    }

    [Fact]
    public void KappaCannoneer_HasImproviseAndWardKeywordMarkers()
    {
        using var game = new TestGame();
        var kappa = game.Game.CreateCard(game.Alice, KappaCannoneerFactory.CardName);
        var keywords = kappa.Abilities.OfType<KeywordAbility>().ToList();

        keywords.Should().Contain(k => k.Keyword == "Improvise",
            "CR 702.127 — Improvise marker");
        keywords.Should().Contain(k => k.Keyword == "Ward",
            "CR 702.21 — Ward marker");
    }

    [Fact]
    public void KappaCannoneer_BuildWardEffect_ExposesPrinted4Cost()
    {
        var kappa = KappaCannoneerFactory.Create(_alice);
        var ward = KappaCannoneerFactory.BuildWardEffect(kappa);

        ward.Source.Should().BeSameAs(kappa);
        ward.Cost.Generic.Should().Be(4,
            "Ward {4} — 4 generic");
    }
}
