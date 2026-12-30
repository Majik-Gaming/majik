using Majik.Bot;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.WholeCards;

public sealed class ReplacedModeCardsInAFourBotGameTests(ITestOutputHelper output)
{
    [Fact]
    public async Task SixReplacedCardsAreCastInASeededFourSeatGame()
    {
        const int seed = 43;
        var deck = new TestSeat(Deck: Enumerable.Repeat("Swamp", 8).ToArray());
        using var game = new TestGame(deck, deck, deck, seed, dave: deck, playersGame: true);
        for (var i = 0; i < game.Players.Count; i++)
        {
            var seat = game.Players[i];
            game.SetAgent(seat, i % 2 == 0
                ? new BotPlayerAgent(seat, new BotConfig("Default", RandomSeed: seed + i, Strategy: "heuristic"))
                : new HeuristicBotAgent());
        }

        // What each of the cards has something to do with: a blue creature, an artifact, an enchantment and creatures.
        foreach (var player in game.Players.Skip(2))
            foreach (var name in new[] { "Storm Crow", "Mind Stone", "Glorious Anthem", "Grizzly Bears", "Memnite" })
                game.Place(player, name);
        var cards = new[]
        {
            game.Place(game.Alice, "Pyroblast", ZoneType.Hand),
            game.Place(game.Alice, "Pick Your Poison", ZoneType.Hand),
            game.Place(game.Alice, "Brotherhood's End", ZoneType.Hand),
            game.Place(game.Bob, "Sheoldred's Edict", ZoneType.Hand),
            game.Place(game.Bob, "Warping Wail", ZoneType.Hand),
            game.Place(game.Bob, "All Is Dust", ZoneType.Hand),
        };
        foreach (var player in new[] { game.Alice, game.Bob })
            foreach (var land in new[] { "Swamp", "Swamp", "Mountain", "Mountain", "Mountain", "Forest", "Wastes", "Wastes" })
                game.Place(player, land);

        var casts = game.Record<SpellCastEvent>();
        GameDriver.GameResult? played = null;
        var bytes = await AllocationMeasurement.ObserveProcessBytesAsync(async () =>
        {
            played = await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 36).WaitAsync(HangGuard.Bound);
        });
        var result = Assert.IsType<GameDriver.GameResult>(played);
        output.WriteLine($"Seed {seed}: {result.TurnsPlayed} turns, {casts.Count} spells cast, {bytes} bytes allocated: "
            + string.Join(", ", casts.Select(cast => cast.Spell.Card.Name)));

        Assert.All(cards, card => Assert.Contains(casts, cast => ReferenceEquals(cast.Spell.Card, card)));
        Assert.Equal(4, result.Standing.Rows.Count);
    }
}
