using Majik.Bot;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.WholeCards;

public sealed class ReplacedLandAndTurnFactCardsInAFourBotGameTests(ITestOutputHelper output)
{
    [Fact]
    public async Task BotsPlayFiveReplacedCardsInASeededFourSeatGame()
    {
        const int seed = 41;
        var deck = new TestSeat(Deck: Enumerable.Repeat("Swamp", 8).ToArray());
        using var game = new TestGame(deck, deck, deck, seed, dave: deck, playersGame: true);
        for (var i = 0; i < game.Players.Count; i++)
        {
            var seat = game.Players[i];
            game.SetAgent(seat, i % 2 == 0
                ? new BotPlayerAgent(seat, new BotConfig("Default", RandomSeed: seed + i, Strategy: "heuristic"))
                : new HeuristicBotAgent());
        }

        foreach (var land in new[] { "Forest", "Forest", "Forest", "Swamp", "Plains" })
            game.Place(game.Alice, land);
        foreach (var land in new[] { "Forest", "Swamp", "Plains", "Mountain", "Island", "Wastes" })
            game.Place(game.Bob, land);
        var cabin = game.Place(game.Alice, "Gingerbread Cabin", ZoneType.Hand);
        var field = game.Place(game.Bob, "Field of the Dead", ZoneType.Hand);
        var spells = new[]
        {
            game.Place(game.Alice, "Badgermole Cub", ZoneType.Hand),
            game.Place(game.Alice, "Lunar Convocation", ZoneType.Hand),
            game.Place(game.Bob, "Cori-Steel Cutter", ZoneType.Hand),
        };
        var casts = game.Record<SpellCastEvent>();
        var moves = game.Record<CardMovedEvent>();
        GameDriver.GameResult? played = null;
        var bytes = await AllocationMeasurement.ObserveProcessBytesAsync(async () =>
        {
            played = await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 36).WaitAsync(HangGuard.Bound);
        });

        var result = Assert.IsType<GameDriver.GameResult>(played);
        output.WriteLine($"Seed {seed}: {result.TurnsPlayed} turns, {casts.Count} spells cast, {bytes} bytes allocated.");
        Assert.All(spells, card => Assert.Contains(casts, cast => ReferenceEquals(cast.Spell.Card, card)));
        Assert.All(new[] { cabin, field }, land => Assert.Contains(moves, move =>
            ReferenceEquals(move.ArrivedCard, land) && move.ToZone == ZoneType.Battlefield));
        Assert.NotNull(result.Winner);
        Assert.Equal(4, result.Standing.Rows.Count);
    }
}
