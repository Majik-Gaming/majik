using Majik.Bot;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.WholeCards;

public sealed class GraveyardAndBoardModesInAFourBotGameTests
{
    internal static TestGame Game(bool desktop)
    {
        const int seed = 59;
        var deck = new TestSeat(Deck: Enumerable.Repeat("Forest", 8).ToArray());
        var game = new TestGame(deck, deck, deck, seed, dave: deck, playersGame: true);
        for (var i = 0; i < game.Players.Count; i++)
        {
            var player = game.Players[i];
            game.SetAgent(player, (i % 2 == 0) == desktop
                ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed + i, Strategy: "heuristic"))
                : new HeuristicBotAgent());
        }

        return game;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GraveyardExileTakesAnOpponentsUsefulCardsAndKeepsItsOwn(bool desktop)
    {
        foreach (var (name, mana) in new[] { ("Shred Memory", "CB"), ("Jund Charm", "BRG") })
        {
            using var game = Game(desktop);
            var you = game.Alice;
            var rival = game.Players[^1];
            var spell = game.Place(you, name, ZoneType.Hand);
            var yours = game.Place(you, "Hellspark Elemental", ZoneType.Graveyard);
            var theirs = game.Place(rival, "Hellspark Elemental", ZoneType.Graveyard);
            game.SetTurn(you);
            game.AddMana(you, mana);
            await game.ResolveAsync().WaitAsync(HangGuard.Bound);

            Assert.Equal(ZoneType.Graveyard, spell.Zone);
            Assert.Equal(ZoneType.Exile, theirs.Zone);
            Assert.Equal(ZoneType.Graveyard, yours.Zone);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DigsiteConservatorIsKeptWhenOnlyTheBotsOwnGraveyardWouldPayOff(bool desktop)
    {
        using var game = Game(desktop);
        var you = game.Alice;
        var conservator = game.Place(you, "Digsite Conservator");
        var yours = game.Place(you, "Hellspark Elemental", ZoneType.Graveyard);
        game.SetTurn(you);
        game.AddMana(you, "CCCC");
        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        Assert.Equal(ZoneType.Battlefield, conservator.Zone);
        Assert.Equal(ZoneType.Graveyard, yours.Zone);
    }
}
