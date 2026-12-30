using Majik.Bot;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.WholeCards;

public sealed class ConditionalLandManaInAFourBotGameTests(ITestOutputHelper output)
{
    [Fact]
    public async Task BothBotsPayWithTheFiveLandDefinitions()
    {
        const int seed = 41;
        var deck = new TestSeat(Deck: Enumerable.Repeat("Wastes", 8).ToArray());
        using var game = new TestGame(deck, deck, deck, seed, dave: deck, playersGame: true);
        for (var i = 0; i < game.Players.Count; i++)
        {
            var player = game.Players[i];
            game.SetAgent(player, i % 2 == 0
                ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed + i, Strategy: "heuristic"))
                : new HeuristicBotAgent());
        }

        var lands = new[] { "Urza's Mine", "Urza's Power Plant", "Urza's Tower", "Wastewood Verge" }
            .Select(name => game.Place(game.Alice, name)).Append(game.Place(game.Bob, "Blazemire Verge")).ToArray();
        game.Place(game.Bob, "Swamp");
        var spells = new[]
        {
            game.Place(game.Alice, "Devourer of Destiny", ZoneType.Hand),
            game.Place(game.Alice, "Llanowar Elves", ZoneType.Hand),
            game.Place(game.Bob, "Krenko's Command", ZoneType.Hand),
        };
        var tapped = game.Record<PermanentTappedEvent>();
        var casts = game.Record<SpellCastEvent>();
        GameDriver.GameResult? played = null;
        var bytes = await AllocationMeasurement.ObserveProcessBytesAsync(async () =>
        {
            played = await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 40).WaitAsync(HangGuard.Bound);
        });

        var result = Assert.IsType<GameDriver.GameResult>(played);
        Assert.All(spells, spell => Assert.Contains(casts, cast => ReferenceEquals(cast.Spell.Card, spell)));
        Assert.All(lands, land => Assert.Contains(tapped, tap => ReferenceEquals(tap.Permanent, land)));
        Assert.NotNull(result.Winner);
        Assert.Equal(4, result.Standing.Rows.Count);
        output.WriteLine($"Seed {seed}: {result.TurnsPlayed} turns, {casts.Count} spells, {bytes:N0} allocated bytes.");
    }
}
