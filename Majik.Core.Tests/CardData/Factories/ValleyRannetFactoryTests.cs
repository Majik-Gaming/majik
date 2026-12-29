using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Cards;
using Majik.Core.Players;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

[Trait("Color", "M")]
public class ValleyRannetFactoryTests
{
    private readonly Player _alice = new("Alice", 20);

    [Fact]
    public void ValleyRannet_Identity_Beast63()
    {
        var card = (Creature)NamedCardFactory.Create("Valley Rannet", _alice);

        card.Name.Should().Be("Valley Rannet");
        card.ManaCost.ToString().Should().Be("{4}{R}{G}");
        card.BasePower.Should().Be(6);
        card.BaseToughness.Should().Be(3);
        card.HasType(CardType.Creature).Should().BeTrue();
        card.HasSubtype(CardSubtype.Beast).Should().BeTrue();
        card.Owner.Should().BeSameAs(_alice);
        card.Controller.Should().BeSameAs(_alice);
    }
}
