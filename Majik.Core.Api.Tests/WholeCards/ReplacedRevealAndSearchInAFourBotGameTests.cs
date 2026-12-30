using Majik.Bot;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.WholeCards;

public sealed class ReplacedRevealAndSearchInAFourBotGameTests(ITestOutputHelper output)
{
    [Fact]
    public async Task FiveCardsAreCastInASeededFourSeatGame()
    {
        const int seed = 61;
        var fixture = new TestSeat(Deck: Enumerable.Repeat("Swamp", 7).Concat(["Grizzly Bears", "Darksteel Myr", "Lord of the Pit"]).ToArray());
        using var game = new TestGame(fixture, fixture, fixture, seed, dave: fixture, playersGame: true);
        for (var i = 0; i < game.Players.Count; i++)
        {
            var player = game.Players[i];
            game.SetAgent(player, i % 2 == 0
                ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed + i, Strategy: "heuristic"))
                : new HeuristicBotAgent());
            foreach (var land in new[] { "Wastes", "Wastes", "Swamp", "Swamp", "Mountain", "Mountain" })
                game.Place(player, land);
            game.Place(player, "Colossal Dreadmaw", ZoneType.Hand);
        }
        var cards = new[]
        {
            game.Place(game.Alice, "Thoughtseize", ZoneType.Hand),
            game.Place(game.Alice, "Containment Construct", ZoneType.Hand),
            game.Place(game.Bob, "Thought-Knot Seer", ZoneType.Hand),
            game.Place(game.Bob, "Cynical Loner", ZoneType.Hand),
            game.Place(game.Carol, "Magmatic Channeler", ZoneType.Hand),
        };
        var casts = game.Record<SpellCastEvent>();
        GameDriver.GameResult? result = null;
        var bytes = await AllocationMeasurement.ObserveProcessBytesAsync(async () =>
            result = await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 60).WaitAsync(HangGuard.Bound));

        Assert.Equal(4, Assert.IsType<GameDriver.GameResult>(result).Standing.Rows.Count);
        Assert.All(cards, card => Assert.Contains(casts, cast => ReferenceEquals(cast.Spell.Card, card)));
        output.WriteLine($"Seed {seed}: {result!.TurnsPlayed} turns, {casts.Count} casts, {bytes} bytes allocated.");
    }
}
