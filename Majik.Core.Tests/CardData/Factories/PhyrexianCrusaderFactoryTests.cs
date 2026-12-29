using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;
using Xunit;
using Creature = Majik.Core.Cards.Creature;

namespace Majik.Core.Tests.CardData.Factories;

[Trait("Color", "B")]
public class PhyrexianCrusaderFactoryTests
{
    private readonly Player _alice = new("Alice", 20);

    [Fact]
    public void PhyrexianCrusader_Identity()
    {
        var c = (Creature)NamedCardFactory.Create("Phyrexian Crusader", _alice);

        c.Name.Should().Be("Phyrexian Crusader");
        c.ManaCost.Should().Be("{1}{B}{B}");
        c.HasType(CardType.Creature).Should().BeTrue();
        c.HasType(CardType.Artifact).Should().BeFalse(
            "Phyrexian Crusader is a plain Creature, not an Artifact Creature");
        c.HasSubtype(CardSubtype.Phyrexian).Should().BeTrue();
        c.HasSubtype(CardSubtype.Knight).Should().BeTrue();
        c.BasePower.Should().Be(2);
        c.BaseToughness.Should().Be(2);
        c.Owner.Should().BeSameAs(_alice);
        c.Controller.Should().BeSameAs(_alice);
    }

    [Fact]
    public void PhyrexianCrusader_HasProtectionFromColor_OtherColors_False()
    {
        var c = (Creature)NamedCardFactory.Create("Phyrexian Crusader", _alice);

        Protection.HasProtectionFromColor(c, ManaColor.Blue).Should().BeFalse();
        Protection.HasProtectionFromColor(c, ManaColor.Black).Should().BeFalse();
        Protection.HasProtectionFromColor(c, ManaColor.Green).Should().BeFalse();
    }
}
