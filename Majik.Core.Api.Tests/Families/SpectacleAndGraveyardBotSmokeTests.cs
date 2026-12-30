using Majik.Bot;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class SpectacleAndGraveyardBotSmokeTests
{
    [Fact]
    public async Task FiveCardsArePlayedInASeededFourSeatGame()
    {
        const int seed = 617;
        using var game = new TestGame(Seat("Mountain"), Seat("Forest"), Seat("Island"), seed: seed,
            dave: Seat("Swamp"), playersGame: true);
        var cards = new[] { "Skewer the Critics", "Endurance", "Demilich", "Blade Juggler", "Light Up the Stage" };
        var lands = new[] { "Mountain", "Forest", "Island", "Swamp" };
        for (var i = 0; i < game.Players.Count; i++)
        {
            var player = game.Players[i];
            game.SetAgent(player, i % 2 == 0
                ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed + i, Strategy: "heuristic"))
                : new HeuristicBotAgent());
            for (var land = 0; land < 6; land++) game.Place(player, lands[i]);
            game.Place(player, cards[i], ZoneType.Hand);
        }
        game.Place(game.Bob, "Centaur Courser");
        var threat = game.Place(game.Players[^1], "Deep Analysis", ZoneType.Graveyard);
        game.Place(game.Alice, cards[^1], ZoneType.Hand);
        var casts = game.Record<SpellCastEvent>();
        for (var turn = 0; turn < 8 && !cards.All(Cast); turn++)
        {
            var player = game.Players[turn % game.Players.Count];
            if (player.IsInGame) await game.RunTurnAsync(player, turn + 2);
        }

        Assert.All(cards, card => Assert.True(Cast(card), $"The bot did not cast {card}."));
        Assert.Equal(ZoneType.Library, threat.Zone);

        bool Cast(string card) => casts.Any(cast => cast.Spell.Card.Name == card);

        static TestSeat Seat(string name) => new(Deck: [.. Enumerable.Repeat(name, 12)]);
    }
}
