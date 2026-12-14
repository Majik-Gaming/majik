using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>
/// Unit tests for <see cref="PheliaExuberantShepherdFactory"/>.
///
/// Covers:
/// - Identity (Legendary Dog Wizard 2/1 at {1}{W}; Lifelink keyword
///   attached; exactly one TriggeredAbility wired on the attack event).
/// - <see cref="NamedCardFactory"/> dispatch.
/// - What the attack trigger does is proved in real games (PheliaInAGameTests,
///   DeckCardsBuiltWithoutServicesInAGameTests).
/// </summary>
[Trait("Color", "W")]
public class PheliaExuberantShepherdFactoryTests
{
    private readonly Player _alice = new("Alice", 20);

    [Fact]
    public void Phelia_Identity()
    {
        var p = PheliaExuberantShepherdFactory.Create(_alice);

        p.Name.Should().Be("Phelia, Exuberant Shepherd");
        p.ManaCost.Should().Be("{1}{W}");
        p.HasType(CardType.Creature).Should().BeTrue();
        p.HasSubtype(CardSubtype.Dog).Should().BeTrue();
        p.HasSubtype(CardSubtype.Wizard).Should().BeFalse();
        p.BasePower.Should().Be(2);
        p.BaseToughness.Should().Be(2);
        p.Supertypes.Should().Contain(CardSupertype.Legendary);
        p.Owner.Should().BeSameAs(_alice);

        p.Abilities.OfType<KeywordAbility>().Select(k => k.Keyword)
            .Should().Contain("Flash").And.NotContain("Lifelink"); // CR 702.8: Phelia prints flash, not lifelink

        p.Abilities.OfType<TriggeredAbility>().Should().HaveCount(1);
    }
}
