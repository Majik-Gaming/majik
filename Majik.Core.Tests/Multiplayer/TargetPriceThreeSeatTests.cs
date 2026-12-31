using Majik.Core.CardData;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

public sealed class TargetPriceThreeSeatTests
{
    [Fact]
    [ThreeSeatProof("Boreal Elemental", 2, OpponentWordings.AnOpponent)]
    public async Task EachOpponentPaysForTargetingTheElemental()
    {
        using var game = new TestGame(carol: new());
        var source = game.Place(game.Alice, "Boreal Elemental");
        foreach (var player in game.Players)
        {
            var spell = game.Place(player, "Giant Growth", ZoneType.Hand);
            game.AddMana(player, player == game.Alice ? "G" : "2G");
            Assert.True(await game.CastAsync(player, spell, source));
            Assert.True(player.ManaPool.IsEmpty);
            await game.ResolveAsync();
        }
    }
}
