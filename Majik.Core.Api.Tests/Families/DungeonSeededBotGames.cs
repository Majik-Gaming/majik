using Majik.Bot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Decisions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[OwnCardRows("seeded four-seat games play the released dungeon cards with both bots")]
public sealed class DungeonSeededBotGames
{
    [Theory]
    [InlineData("Aarakocra Sneak", 309, true, true)]
    [InlineData("Goliath Paladin", 727, true, false)]
    [InlineData("Veteran Dungeoneer", 70149, false, true)]
    public async Task BothBotsFinishAGameWithTheDungeonCards(string name, int seed, bool initiative, bool clientCasts)
    {
        TestSeat Seat() => new(Deck: [.. Enumerable.Repeat("Plains", 5)]);
        using var game = new TestGame(Seat(), Seat(), Seat(), seed, dave: Seat(), playersGame: true);
        for (var i = 0; i < game.Players.Count; i++)
        {
            var player = game.Players[i];
            var clientSeat = (i % 2 == 0) == clientCasts;
            game.SetAgent(player, clientSeat
                ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed + i))
                : new HeuristicBotAgent());
        }
        foreach (var land in new[] { "Island", "Plains", "Plains", "Plains", "Plains" })
            game.Place(game.Alice, land);
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        var casts = game.Record<SpellCastEvent>();
        var moves = game.Record<VentureMarkerMovedEvent>();

        var result = await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 30).WaitAsync(HangGuard.Bound);

        Assert.Contains(casts, cast => cast.Spell.Card == card);
        Assert.Contains(moves, move => move.Player == game.Alice && move.Dungeon.Definition.IsUndercity == initiative);
        Assert.NotNull(result.Winner);
        Assert.Equal(4, result.Standing.Rows.Count);
        Assert.Equal(0, game.Services.Decisions.FallbacksTaken);
        Assert.Equal(0, game.Services.Decisions.IllegalAnswers(SeatKind.Bot));
    }
}
