using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

[Trait("Color", "M")]
public class GlimpseTheUnthinkableFactoryTests
{
    private readonly Player _alice = new("Alice", 20);

    [Fact]
    public void Glimpse_Identity_SorceryUBCost()
    {
        var card = (Sorcery)NamedCardFactory.Create("Glimpse the Unthinkable", _alice);

        card.Name.Should().Be("Glimpse the Unthinkable");
        card.HasType(CardType.Sorcery).Should().BeTrue();
        card.ManaCost.Should().Be("{U}{B}");
        card.ManaCostValue.TotalValue.Should().Be(2);
        var colors = CardColors.GetColors(card);
        colors.Should().Contain(ManaColor.Blue);
        colors.Should().Contain(ManaColor.Black);
        card.Owner.Should().BeSameAs(_alice);
        card.Controller.Should().BeSameAs(_alice);
    }
}
