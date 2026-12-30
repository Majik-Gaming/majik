using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.WholeCards;

public sealed class StaticStatusCardsInAFourBotGameTests
{
    [Theory]
    [InlineData(17)]
    [InlineData(41)]
    public async Task BothBotsNameTheirOwnTypeOrTheOneThatHurtsThenFinishTheGame(int seed)
    {
        var deck = new TestSeat(Deck: Enumerable.Repeat("Forest", 8).ToArray());
        using var game = new TestGame(deck, deck, deck, seed, dave: deck, playersGame: true);
        for (var i = 0; i < game.Players.Count; i++)
        {
            var player = game.Players[i];
            game.SetAgent(player, i % 2 == 0
                ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed + i, Strategy: "heuristic"))
                : new HeuristicBotAgent());
        }

        var bear = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var goblins = game.Players.Where(player => player != game.Bob)
            .Select(player => game.Place(player, new Creature("Fixture Scout", "", 1, 1, subtypes: [CardSubtype.Goblin])))
            .ToArray();
        // Alice knows her own deck, and nothing of the other hands and libraries (CR 400.2).
        for (var i = 0; i < 2; i++) game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);
        foreach (var other in game.Players.Skip(1))
            for (var i = 0; i < 4; i++) game.Place(other, "Llanowar Elves", i % 2 == 0 ? ZoneType.Hand : ZoneType.Library);
        var triumph = await game.EnterAsync(game.Alice, "Shared Triumph");
        Assert.Equal("Bear", CreatureTypes.ChosenFor(triumph));
        Assert.Equal(3, bear.GetEffectiveToughness());

        var plague = await game.EnterAsync(game.Bob, "Engineered Plague");
        Assert.Equal("Goblin", CreatureTypes.ChosenFor(plague));
        game.CheckStateBasedActions();
        Assert.All(goblins, goblin => Assert.Equal(ZoneType.Graveyard, goblin.Zone));
        game.Enter(game.Alice, "Castle");
        Assert.Equal(5, bear.GetEffectiveToughness());

        var result = Assert.IsType<GameDriver.GameResult>(
            await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 60).WaitAsync(HangGuard.Bound));
        Assert.NotNull(result.Winner);
        Assert.Equal(4, result.Standing.Rows.Count);
    }
}
