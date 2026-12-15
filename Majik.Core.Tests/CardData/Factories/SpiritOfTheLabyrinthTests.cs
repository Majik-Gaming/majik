using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardData.Factories;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

/// <summary>Shape and dispatcher tests for Spirit of the Labyrinth.</summary>
[Collection(nameof(StaticRegistryCollection))]
[Trait("Color", "W")]
public class SpiritOfTheLabyrinthTests
{
    private readonly Player _alice = new("Alice", 20);

    [Fact]
    public void Spirit_HasCorrectIdentity_TypesSubtype_AndPowerToughness()
    {
        var spirit = SpiritOfTheLabyrinthFactory.Create(_alice);

        spirit.Name.Should().Be("Spirit of the Labyrinth");
        spirit.ManaCost.Should().Be("{1}{W}");
        spirit.HasType(CardType.Creature).Should().BeTrue();
        spirit.HasType(CardType.Enchantment).Should().BeTrue();
        spirit.HasSubtype(CardSubtype.Spirit).Should().BeTrue();
        spirit.Power.Should().Be(3);
        spirit.Toughness.Should().Be(1);
        spirit.Owner.Should().BeSameAs(_alice);
        spirit.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void NamedCardFactory_RoutesSpiritOfTheLabyrinth_ToFactory()
    {
        var card = NamedCardFactory.Create("Spirit of the Labyrinth", _alice);

        card.Should().BeOfType<Creature>();
        card.Name.Should().Be("Spirit of the Labyrinth");
        card.HasType(CardType.Enchantment).Should().BeTrue();
        card.HasSubtype(CardSubtype.Spirit).Should().BeTrue();
    }
}
