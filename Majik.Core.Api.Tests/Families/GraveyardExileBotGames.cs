using Majik.Bot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What the bots do with graveyard exile when there is nothing of an opponent's to take, or too much.</summary>
[OwnCardRows("whether a bot pays with a card of its own graveyard, and which one")]
public sealed class GraveyardExileBotGames
{
    private static TestGame Four(bool client)
    {
        var seat = new TestSeat(Deck: Enumerable.Repeat("Forest", 6).ToArray());
        var game = new TestGame(seat, seat, seat, dave: seat);
        foreach (var player in game.Players)
            game.SetAgent(player, client
                ? new BotPlayerAgent(player, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 37))
                : new HeuristicBotAgent());
        return game;
    }

    /// <summary>The token is the point: the bot pays with a spare creature card of its own and keeps the one with unearth.</summary>
    [Theory]
    [InlineData("Necrogenesis")]
    [InlineData("Cemetery Reaper")]
    [InlineData("Selesnya Eulogist")]
    public async Task TheClientBotMakesATokenFromItsOwnSpareCreatureCard(string name)
    {
        using var game = Four(client: true);
        game.Place(game.Alice, name);
        for (var i = 0; i < 6; i++) game.Place(game.Alice, i % 2 == 0 ? "Swamp" : "Forest");
        // Populate needs a creature token to copy.
        if (name == "Selesnya Eulogist") await MakeToken(game);
        var tokens = Tokens(game);
        var spare = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        var unearth = game.Place(game.Alice, "Hellspark Elemental", ZoneType.Graveyard);

        await game.RunTurnAsync(game.Alice);
        await game.RunTurnAsync(game.Bob);

        Assert.Equal((ZoneType.Exile, ZoneType.Graveyard), (spare.Zone, unearth.Zone));
        Assert.Equal(tokens + 1, Tokens(game));
    }

    /// <summary>The charge counter pays for a Golem, so a spare artifact card of any graveyard is enough. The bot keeps one it can
    /// use itself, and spends the counter before it earns another.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheClientBotChargesAConversionChamberAndSpendsTheCounter(bool own)
    {
        using var game = Four(client: true);
        var chamber = (Permanent)game.Place(game.Alice, "Conversion Chamber");
        for (var i = 0; i < 4; i++) game.Place(game.Alice, "Forest");
        var useful = game.Place(game.Alice, "Scrapheap Scrounger", ZoneType.Graveyard);

        await game.RunTurnAsync(game.Alice);
        Assert.Equal((ZoneType.Graveyard, 0), (useful.Zone, chamber.Counters.Count(CounterType.Charge)));

        for (var i = 0; i < 3; i++) game.Place(own ? game.Alice : game.Players[^1], "Mind Stone", ZoneType.Graveyard);
        await game.RunTurnAsync(game.Alice, turn: 6);
        Assert.Equal((1, 0), (chamber.Counters.Count(CounterType.Charge), Tokens(game)));
        await game.RunTurnAsync(game.Alice, turn: 10);
        Assert.Equal((0, 1), (chamber.Counters.Count(CounterType.Charge), Tokens(game)));
        Assert.Equal(ZoneType.Graveyard, useful.Zone);
    }

    [Fact]
    public async Task TheClientBotDoesNotPopulateWithoutAToken()
    {
        using var game = Four(client: true);
        game.Place(game.Alice, "Selesnya Eulogist");
        for (var i = 0; i < 6; i++) game.Place(game.Alice, "Forest");
        var card = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);

        await game.RunTurnAsync(game.Alice);

        Assert.Equal(ZoneType.Graveyard, card.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsKeepALifeGainingExileForAThreat(bool client)
    {
        using var game = Four(client);
        game.Place(game.Alice, "Creakwood Ghoul");
        for (var i = 0; i < 8; i++) game.Place(game.Alice, "Swamp");
        var own = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);
        var theirs = game.Place(game.Bob, "Grizzly Bears", ZoneType.Graveyard);

        await game.RunTurnAsync(game.Alice);

        Assert.Equal((ZoneType.Graveyard, ZoneType.Graveyard), (own.Zone, theirs.Zone));
    }

    /// <summary>CR 603.3d: the trigger must have a target. With only its own cards to name the bot gives up the least of them.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsGiveUpTheirLeastUsefulCardToAMandatoryTrigger(bool client)
    {
        using var game = Four(client);
        game.Place(game.Alice, "Swamp");
        var lantern = game.Place(game.Alice, "Soul-Guide Lantern", ZoneType.Hand);
        var unearth = game.Place(game.Alice, "Hellspark Elemental", ZoneType.Graveyard);
        var spare = game.Place(game.Alice, "Grizzly Bears", ZoneType.Graveyard);

        await game.RunTurnAsync(game.Alice);

        Assert.Equal((ZoneType.Battlefield, ZoneType.Exile, ZoneType.Graveyard), (lantern.Zone, spare.Zone, unearth.Zone));
    }

    private static int Tokens(TestGame game) =>
        game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Count(card => card.IsToken);

    private static async Task MakeToken(TestGame game)
    {
        var maker = game.Place(game.Alice, "Raise the Alarm", ZoneType.Hand);
        game.AddMana(game.Alice, "1W");
        Assert.True(await game.CastAsync(game.Alice, maker));
        await game.ResolveAsync();
    }
}
