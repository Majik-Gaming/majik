using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Payments that need the extra mana of a triggered mana ability (CR 605.4a, 601.2g, 106.12a).</summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class TappedForManaPaymentInAGameTests
{
    [Fact]
    public async Task ForsakenMonumentAndWastesPayTwo_WithOneTap()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Forsaken Monument");
        var wastes = (Permanent)game.Place(game.Alice, "Wastes");
        var stone = game.Place(game.Alice, "Mind Stone", ZoneType.Hand);

        (await game.CastAsync(game.Alice, stone)).Should().BeTrue();
        await game.ResolveAsync();

        wastes.IsTapped.Should().BeTrue();
        stone.Zone.Should().Be(ZoneType.Battlefield);
        game.Alice.ManaPool.Total.Should().Be(0, "both mana were spent");
    }
}
