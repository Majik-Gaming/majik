using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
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

    /// <summary>Exile from a graveyard is worth a card only when an opponent has something there to answer. The other modes and
    /// the caster's own graveyard don't make it so.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASpellThatOnlyHasGraveyardExileToOfferWaitsForAnOpponentsUsefulCard(bool desktop)
    {
        foreach (var (name, mana) in new[]
        {
            ("Break Ties", "CCW"), ("Return to Nature", "CG"), ("Jund Charm", "BRG"), ("Shred Memory", "CB"),
        })
        foreach (var useful in new[] { false, true })
        {
            using var game = Game(desktop);
            var you = game.Alice;
            var spell = game.Place(you, name, ZoneType.Hand);
            var yours = game.Place(you, "Shivan Dragon", ZoneType.Graveyard);
            var theirs = game.Place(game.Players[^1], useful ? "Hellspark Elemental" : "Grizzly Bears", ZoneType.Graveyard);
            game.SetTurn(you);
            game.AddMana(you, mana);
            await game.ResolveAsync().WaitAsync(HangGuard.Bound);

            Assert.Equal((name, useful ? ZoneType.Graveyard : ZoneType.Hand), (name, spell.Zone));
            Assert.Equal((name, useful ? ZoneType.Exile : ZoneType.Graveyard), (name, theirs.Zone));
            Assert.Equal((name, ZoneType.Graveyard), (name, yours.Zone));
        }
    }

    /// <summary>The destruction at the end step takes the Pyromancer and its controller's own Goblins too.</summary>
    [Theory]
    [InlineData(false, 0, 0, 20, false)]
    [InlineData(true, 0, 0, 20, false)]
    [InlineData(false, 0, 3, 20, true)]
    [InlineData(true, 0, 3, 20, true)]
    [InlineData(false, 3, 0, 20, false)]
    [InlineData(true, 3, 0, 20, false)]
    [InlineData(false, 3, 0, 12, true)]
    [InlineData(true, 3, 0, 12, true)]
    public async Task GoblinPyromancerWaitsUntilItCostsTheOthersMoreOrItsAttackKills(
        bool desktop, int own, int theirs, int life, bool cast)
    {
        using var game = Game(desktop);
        var you = game.Alice;
        var pyromancer = game.Place(you, "Goblin Pyromancer", ZoneType.Hand);
        for (var i = 0; i < own; i++)
            game.Place(you, new Creature("Own Goblin", "{R}", 1, 1, subtypes: [CardSubtype.Goblin])).ClearSummoningSickness();
        for (var i = 0; i < theirs; i++)
            game.Place(game.Bob, new Creature("Their Goblin", "{R}", 1, 1, subtypes: [CardSubtype.Goblin]));
        if (life < 20)
            using (game.Game.EnterScope()) game.Bob.LoseLife(20 - life);
        game.SetTurn(you);
        game.AddMana(you, "CCCR");
        await game.ResolveAsync().WaitAsync(HangGuard.Bound);

        Assert.Equal(cast ? ZoneType.Battlefield : ZoneType.Hand, pyromancer.Zone);
    }
}
