using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

[Trait("Color", "U")]
public class ThoughtScourFactoryTests
{
    private readonly Player _alice = new("Alice", 20);

    [Fact]
    public void ThoughtScour_Identity_InstantOneBlueCost()
    {
        var card = (Instant)NamedCardFactory.Create("Thought Scour", _alice);

        card.Name.Should().Be("Thought Scour");
        card.HasType(CardType.Instant).Should().BeTrue();
        card.ManaCost.Should().Be("{U}");
        card.ManaCostValue.TotalValue.Should().Be(1);
        var colors = CardColors.GetColors(card);
        colors.Should().Contain(ManaColor.Blue);
        colors.Should().NotContain(ManaColor.Black);
        card.Owner.Should().BeSameAs(_alice);
        card.Controller.Should().BeSameAs(_alice);
    }
}
