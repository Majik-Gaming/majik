using FluentAssertions;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData.Factories;

public class StitchersSupplierFactoryTests
{
    [Fact]
    public async Task StitchersSupplier_LibrarySmallerThanThree_MillsRemaining()
    {
        using var game = new TestGame(alice: new(Deck: ["Forest", "Island"]));
        var remaining = game.Alice.Zones.Library.GetCards().ToArray();
        game.Enter(game.Alice, "Stitcher's Supplier");

        await game.ResolveAsync();

        game.Alice.Zones.Library.GetCards().Should().BeEmpty();
        game.Alice.Zones.Graveyard.GetCards().Should().BeEquivalentTo(remaining);
        game.Alice.HasLost.Should().BeFalse("milling is not drawing (CR 701.13, 704.5b)");
    }
}
