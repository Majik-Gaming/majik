using Majik.Bot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Decisions;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("seeded four-seat games play the released dungeon cards with both bots")]
public sealed class DungeonSeededBotGames
{
    [Theory]
    [InlineData("Aarakocra Sneak", 309, true)]
    [InlineData("Goliath Paladin", 727, true)]
    [InlineData("Veteran Dungeoneer", 70149, false)]
    public async Task BothBotsCompleteTurnsAroundTheDungeon(string name, int seed, bool initiative)
    {
        TestSeat Seat() => new(Deck: [.. Enumerable.Repeat("Plains", 12)]);
        using var game = new TestGame(Seat(), Seat(), Seat(), seed, dave: Seat());
        for (var i = 0; i < game.Players.Count; i++)
        {
            var player = game.Players[i];
            game.SetAgent(player, i % 2 == 0
                ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed + i))
                : new HeuristicBotAgent());
        }
        game.SetTurn(game.Alice);
        var moves = game.Record<VentureMarkerMovedEvent>();
        await game.EnterAsync(game.Alice, name);
        await game.ResolveAsync();
        await game.RunTurnAsync(game.Alice);
        await game.RunTurnAsync(game.Bob, turn: 3);

        Assert.Contains(moves, move => move.Player == game.Alice && move.Dungeon.Definition.IsUndercity == initiative);
        Assert.All(game.Players, player => Assert.False(player.HasLost));
        Assert.Empty(game.Services.Stack.GetAll());
        Assert.Equal(0, game.Services.Decisions.FallbacksTaken);
        Assert.Equal(0, game.Services.Decisions.IllegalAnswers(SeatKind.Bot));
    }
}
