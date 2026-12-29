using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Xunit;
using Creature = Majik.Core.Cards.Creature;

namespace Majik.Core.Tests.CardData.Factories;

[Trait("Color", "B")]
public class SkithiryxTheBlightDragonFactoryTests
{
    private readonly Player _alice = new("Alice", 20);

    [Fact]
    public void Skithiryx_Identity()
    {
        var c = (Creature)NamedCardFactory.Create("Skithiryx, the Blight Dragon", _alice);

        c.Name.Should().Be("Skithiryx, the Blight Dragon");
        c.ManaCost.Should().Be("{3}{B}{B}");
        c.HasType(CardType.Creature).Should().BeTrue();
        c.HasSupertype(CardSupertype.Legendary).Should().BeTrue(
            "Skithiryx is Legendary");
        c.HasSubtype(CardSubtype.Phyrexian).Should().BeTrue();
        c.HasSubtype(CardSubtype.Skeleton).Should().BeTrue();
        c.HasSubtype(CardSubtype.Dragon).Should().BeTrue();
        c.BasePower.Should().Be(4);
        c.BaseToughness.Should().Be(4);
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);
    }
}
