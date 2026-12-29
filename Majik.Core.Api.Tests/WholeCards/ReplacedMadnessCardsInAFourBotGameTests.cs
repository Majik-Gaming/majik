using Majik.Bot;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.WholeCards;

public sealed class ReplacedMadnessCardsInAFourBotGameTests(ITestOutputHelper output)
{
    [Fact]
    public async Task FiveReleasedCardsAreCastInASeededFourSeatGame()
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

        game.Place(game.Players[^1], "Craw Wurm");
        game.Place(game.Players[2], "Hill Giant");

        var cards = new[]
        {
            game.Place(game.Alice, "Alchemist's Greeting", ZoneType.Hand),
            game.Place(game.Bob, "Terminal Agony", ZoneType.Hand),
            game.Place(game.Alice, "Incorrigible Youths", ZoneType.Hand),
            game.Place(game.Bob, "Weirded Vampire", ZoneType.Hand),
            game.Place(game.Bob, "Reckless Wurm", ZoneType.Hand),
        };
        foreach (var player in new[] { game.Alice, game.Bob })
        {
            for (var i = 0; i < 5; i++)
            {
                game.Place(player, "Swamp");
                game.Place(player, "Mountain");
            }
        }

        var casts = game.Record<SpellCastEvent>();
        GameDriver.GameResult? played = null;
        var bytes = await AllocationMeasurement.ObserveProcessBytesAsync(async () =>
        {
            played = await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 36).WaitAsync(HangGuard.Bound);
        });
        var result = Assert.IsType<GameDriver.GameResult>(played);
        output.WriteLine($"Seed {seed}: {result.TurnsPlayed} turns, {casts.Count} spells cast, {bytes} bytes allocated.");

        Assert.All(cards, card => Assert.Contains(casts, cast => ReferenceEquals(cast.Spell.Card, card)));
        Assert.NotNull(result.Winner);
        Assert.Equal(4, result.Standing.Rows.Count);
    }
}
