using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

[Trait("Color", "G")]
public class BlightMambaFactoryTests
{
    private readonly Player _alice = new("Alice", 20);

    [Fact]
    public void BlightMamba_Identity()
    {
        var c = (Creature)NamedCardFactory.Create("Blight Mamba", _alice);

        c.Name.Should().Be("Blight Mamba");
        c.ManaCost.Should().Be("{1}{G}");
        c.HasType(CardType.Creature).Should().BeTrue();
        c.HasSubtype(CardSubtype.Phyrexian).Should().BeTrue("Blight Mamba is Phyrexian");
        c.HasSubtype(CardSubtype.Snake).Should().BeTrue("Blight Mamba is a Snake");
        c.BasePower.Should().Be(1);
        c.BaseToughness.Should().Be(1);
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);
    }
}
