using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Cards;
using Majik.Core.Players;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

[Trait("Color", "M")]
public class PaleRecluseFactoryTests
{
    private readonly Player _alice = new("Alice", 20);

    [Fact]
    public void PaleRecluse_Identity_Spider45()
    {
        var card = (Creature)NamedCardFactory.Create("Pale Recluse", _alice);

        card.Name.Should().Be("Pale Recluse");
        card.ManaCost.ToString().Should().Be("{4}{G}{W}");
        card.BasePower.Should().Be(4);
        card.BaseToughness.Should().Be(5);
        card.HasType(CardType.Creature).Should().BeTrue();
        card.HasSubtype(CardSubtype.Spider).Should().BeTrue();
        card.Owner.Should().BeSameAs(_alice);
        card.Controller.Should().BeSameAs(_alice);
    }
}
