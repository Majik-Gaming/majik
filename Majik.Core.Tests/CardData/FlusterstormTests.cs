using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Players;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>Flusterstorm as a new object. Its printed lines are proved in real games.</summary>
public class FlusterstormTests
{
    [Fact]
    public void Create_HasNoControllerBeforeItIsCast()
    {
        var alice = new Player("Alice", 20);
        var fs = new ScryfallCardFactory(EmbeddedCardRepository.Shared).Create("Flusterstorm", alice);

        fs.Owner.Should().BeSameAs(alice);
        fs.Controller.Should().BeNull("CR 109.4 gives the instant a controller while it is a spell");
    }
}
