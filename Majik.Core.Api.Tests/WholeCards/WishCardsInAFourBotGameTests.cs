using Majik.Bot;
using Majik.Bot.Decks;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.WholeCards;

/// <summary>Both bots cast the wishes in one seeded game of four seats, taking from the stock decks' sideboards.</summary>
public sealed class WishCardsInAFourBotGameTests(ITestOutputHelper output)
{
    [Fact]
    public async Task TheWishesAreCastInASeededFourSeatGame()
    {
        const int seed = 4372;
        var deck = Enumerable.Repeat("Swamp", 12).ToArray();
        TestSeat Seat(string stock) => new(Deck: deck, Sideboard: [.. BotDeckCatalog.GetSideboard(stock), "Forest"]);
        using var game = new TestGame(Seat("RubyStorm"), Seat("EldraziTron"), Seat("RubyStorm"), seed,
            dave: Seat("EldraziTron"), playersGame: true);
        for (var i = 0; i < game.Players.Count; i++)
        {
            var seat = game.Players[i];
            game.SetAgent(seat, i % 2 == 0
                ? new BotPlayerAgent(seat, new BotConfig("RubyStorm", RandomSeed: seed + i, Strategy: "heuristic"))
                : new HeuristicBotAgent());
            foreach (var land in new[] { "Mountain", "Island", "Forest", "Swamp", "Swamp", "Mountain" })
                game.Place(seat, land);
        }

        var cards = new[]
        {
            game.Place(game.Alice, "Burning Wish", ZoneType.Hand),
            game.Place(game.Bob, "Living Wish", ZoneType.Hand),
            game.Place(game.Players[2], "Death Wish", ZoneType.Hand),
            game.Place(game.Players[3], "Cunning Wish", ZoneType.Hand),
        };

        var casts = game.Record<SpellCastEvent>();
        GameDriver.GameResult? played = null;
        var bytes = await AllocationMeasurement.ObserveProcessBytesAsync(async () =>
        {
            played = await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 36).WaitAsync(HangGuard.Bound);
        });
        var result = Assert.IsType<GameDriver.GameResult>(played);
        output.WriteLine($"Seed {seed}: {result.TurnsPlayed} turns, {casts.Count} spells cast, {bytes} bytes allocated.");
        foreach (var cast in casts) output.WriteLine($"cast {cast.Spell.Card.Name}");

        Assert.All(cards, card => Assert.Contains(casts, cast => ReferenceEquals(cast.Spell.Card, card)));
        Assert.All(cards, card => Assert.Equal(ZoneType.Exile, card.Zone));
        Assert.Equal(4, result.Standing.Rows.Count);
    }
}
