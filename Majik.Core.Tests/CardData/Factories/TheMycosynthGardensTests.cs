using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

[Trait("Color", "C")]
public class TheMycosynthGardensTests
{
    [Fact]
    public void NamedCardFactory_Dispatches_TheMycosynthGardens()
    {
        using var game = new TestGame();
        NamedCardFactory.Create("The Mycosynth Gardens", game.Alice).Should().BeOfType<Land>();
    }
}
