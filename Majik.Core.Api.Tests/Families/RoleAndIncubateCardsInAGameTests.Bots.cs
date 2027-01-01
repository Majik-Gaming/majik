using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Spells;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>A bot's own turn with the cards that create a Role, incubate, or trade a card for new ones.</summary>
public sealed partial class RoleAndIncubateCardsInAGameTests
{
    private static TestGame BotTurn(bool client, string land, int lands, string[] hand, string[] mine, string[] theirs)
    {
        var game = new TestGame();
        for (var i = 0; i < lands; i++) game.Place(game.Alice, land);
        foreach (var player in game.Players)
            for (var i = 0; i < 6; i++) game.Place(player, land, ZoneType.Library);
        foreach (var name in mine) game.Place(game.Alice, name);
        foreach (var name in theirs) game.Place(game.Bob, name);
        foreach (var name in hand) game.Place(game.Alice, name, ZoneType.Hand);
        Seat(game, client);
        return game;
    }

    private static bool WasCast(TestGame game, string name) =>
        game.Alice.Zones.Graveyard.GetCards().Any(card => card.Name == name);

    /// <summary>CR 303.7a, 704.5z: a second Role of the same player on a creature puts the first into the graveyard.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotsTwoRoles_GoOnTwoCreatures(bool client)
    {
        using var game = BotTurn(client, "Forest", 2, ["Royal Treatment", "Royal Treatment"], ["Grizzly Bears", "Memnite"], []);
        await game.RunTurnAsync(game.Alice);
        Assert.Equal(["Grizzly Bears", "Memnite"], Roles(game).Select(role => role.AttachedTo!.Name).Order());
    }

    /// <summary>The Role's own target is chosen for the Role: a creature the bot keeps, never the one that goes back.</summary>
    [Theory]
    [InlineData("Twisted Fealty", "Mountain", 3, true, false)]
    [InlineData("Twisted Fealty", "Mountain", 3, true, true)]
    [InlineData("Twisted Fealty", "Mountain", 3, false, false)]
    [InlineData("Twisted Fealty", "Mountain", 3, false, true)]
    [InlineData("Witch's Mark", "Mountain", 2, true, false)]
    [InlineData("Witch's Mark", "Mountain", 2, true, true)]
    public async Task TheBotPutsTheSpellsRole_OnACreatureOfItsOwn(string spell, string land, int lands, bool own, bool client)
    {
        using var game = BotTurn(client, land, lands, [spell, "Colossal Dreadmaw"], own ? ["Grizzly Bears"] : [], ["Hill Giant"]);
        await game.RunTurnAsync(game.Alice);
        Assert.True(WasCast(game, spell));
        Assert.Equal(own ? ["Grizzly Bears"] : [], Roles(game).Select(role => role.AttachedTo!.Name));
    }

    /// <summary>CR 701.27, 701.53a: an Incubator's counters are the creature it becomes, so the bot does not give up four for three.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotKeepsTheBiggerIncubator(bool client)
    {
        using var game = BotTurn(client, "Swamp", 1, [], ["Compleated Huntmaster"], []);
        var big = Assert.Single(TokenFactory.CreatePredefined(PredefinedToken.Incubator, game.Alice, zones: game.Services.Zones, plusOneCounters: 4));
        TokenFactory.CreatePredefined(PredefinedToken.Incubator, game.Alice, zones: game.Services.Zones, plusOneCounters: 1);
        await game.RunTurnAsync(game.Alice);
        Assert.True(big.IsPresentOnBattlefield);
        Assert.Equal(4, big.Counters.Count(CounterType.PlusOnePlusOne));
    }

    /// <summary>CR 118.12: with an empty hand the spell would do nothing, so the bot waits; with a card to spare it casts
    /// the spell and takes the two cards.</summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task TheBotTradesACardForTwo_AndNeverCastsTheSpellForNothing(bool holdsACard, bool client)
    {
        using var game = BotTurn(client, "Island", 2, holdsACard ? ["Abandon Attachments", "Colossal Dreadmaw"] : ["Abandon Attachments"], [], []);
        var drawn = game.Record<CardDrawnEvent>();
        var spell = 0;
        game.Services.EventBus.Subscribe<StackObjectAddedEvent>(added => { if (added.StackObject is ISpell) spell++; });
        await game.RunTurnAsync(game.Alice);
        if (holdsACard) Assert.Equal(1, spell);
        // The card of the draw step, and two for each time the spell was cast.
        Assert.Equal(1 + 2 * spell, drawn.Count(draw => draw.Player == game.Alice));
    }
}
