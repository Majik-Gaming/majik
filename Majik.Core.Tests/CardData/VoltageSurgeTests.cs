using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Xunit;

namespace Majik.Core.Tests.CardData;

public sealed class VoltageSurgeTests
{
    [Fact]
    public void NamedCardFactoryBuildsThePrintedInstant()
    {
        var owner = new Player("Alice", 20);
        var card = NamedCardFactory.Create("Voltage Surge", owner);
        card.Should().BeOfType<Instant>();
        card.ManaCost.Should().Be("{R}");
        card.HasType(CardType.Instant).Should().BeTrue();
        card.Owner.Should().BeSameAs(owner);
        card.Controller.Should().BeSameAs(owner);
    }
}
