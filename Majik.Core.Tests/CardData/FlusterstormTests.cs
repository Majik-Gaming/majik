using FluentAssertions;
using Majik.Core.CardData;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

/// <summary>Flusterstorm as a new object. Its printed lines are proved in real games.</summary>
public class FlusterstormTests
{
    [Fact]
    public void Create_HasNoControllerBeforeItIsCast()
    {
        using var game = new TestGame();
        var fs = new ScryfallCardFactory(EmbeddedCardRepository.Shared).Create("Flusterstorm", game.Alice);

        fs.Owner.Should().BeSameAs(game.Alice);
        fs.Controller.Should().BeNull("CR 109.4 gives the instant a controller while it is a spell");
    }
}
