using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class YahenniThreeSeatTests
{
    // CR 102.2: either opponent's creature counts, and your own does not.
    [Fact]
    [ThreeSeatProof("Yahenni, Undying Partisan", 2, OpponentWordings.AnOpponent)]
    public async Task EachOpponentsDyingCreatureGivesACounter_AndYourOwnDoesNot()
    {
        using var game = new TestGame(carol: new TestSeat());
        var yahenni = (Permanent)await game.EnterAsync(game.Alice, "Yahenni, Undying Partisan");
        await game.ResolveAsync();
        var expected = yahenni.GetEffectivePower();
        foreach (var (player, counts) in new[] { (game.Bob, 1), (game.Carol, 1), (game.Alice, 0) })
        {
            var bear = (Permanent)game.Place(player, "Grizzly Bears");
            game.Leave(bear, ZoneType.Graveyard);
            await game.ResolveAsync();
            expected += counts;
            Assert.Equal(expected, yahenni.GetEffectivePower());
        }
    }
}
