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

/// <summary>Both bots cast the replaced search cards, choose X and answer each player's "may search".</summary>
public sealed class ReplacedSearchCardsInAFourBotGameTests(ITestOutputHelper output)
{
    [Fact]
    public async Task FiveReplacedSearchCardsAreCastInASeededFourSeatGame()
    {
        const int seed = 41;
        var deck = new TestSeat(Deck: ["Forest", "Llanowar Elves", "Island", "Ornithopter", "Plains", "Grizzly Bears",
            "Forest", "Opt"]);
        using var game = new TestGame(deck, deck, deck, seed, dave: deck, playersGame: true);
        for (var i = 0; i < game.Players.Count; i++)
        {
            var seat = game.Players[i];
            game.SetAgent(seat, i % 2 == 0
                ? new BotPlayerAgent(seat, new BotConfig("Default", RandomSeed: seed + i, Strategy: "heuristic"))
                : new HeuristicBotAgent());
        }

        var cards = new[]
        {
            game.Place(game.Alice, "Green Sun's Zenith", ZoneType.Hand),
            game.Place(game.Bob, "Veteran Explorer", ZoneType.Hand),
            game.Place(game.Alice, "Spellseeker", ZoneType.Hand),
            game.Place(game.Bob, "Whir of Invention", ZoneType.Hand),
            game.Place(game.Alice, "Outcaster Greenblade", ZoneType.Hand),
        };
        foreach (var player in new[] { game.Alice, game.Bob })
        {
            for (var i = 0; i < 3; i++)
            {
                game.Place(player, "Forest");
                game.Place(player, "Island");
                game.Place(player, "Plains");
            }
        }

        var casts = game.Record<SpellCastEvent>();
        var shuffled = game.Record<LibraryShuffledEvent>();
        GameDriver.GameResult? played = null;
        var bytes = await AllocationMeasurement.ObserveProcessBytesAsync(async () =>
        {
            played = await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 60).WaitAsync(HangGuard.Bound);
        });
        var result = Assert.IsType<GameDriver.GameResult>(played);
        output.WriteLine($"Seed {seed}: {result.TurnsPlayed} turns, {casts.Count} spells cast, "
            + $"{shuffled.Count} shuffles, {bytes} bytes allocated.");

        Assert.All(cards, card => Assert.Contains(casts, cast => ReferenceEquals(cast.Spell.Card, card)));
        Assert.Equal(4, result.Standing.Rows.Count);
    }
}
