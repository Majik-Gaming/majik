using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Both bots exile cards of their library only for a card they can still play and while a library is left to draw
/// from (CR 504.1, 704.5b).</summary>
public sealed class TimedTopPlayBotTests
{
    private static readonly string[] Spread = ["Forest", "Grizzly Bears", "Island", "Shock", "Hill Giant"];

    private static IPlayerAgent Bot(Player you, bool client) =>
        client ? BotSeat.Create(you, "Default", 1, "heuristic") : new HeuristicBotAgent();

    private static TestGame Table(int library) => new(
        new(Deck: [.. Enumerable.Range(0, library).Select(i => Spread[i % Spread.Length])]),
        new(Deck: [.. Enumerable.Repeat("Forest", 40)]));

    // Ten turns with eight free mana: every exiled card is played, and the last five of the library are left for the draws.
    [Theory]
    [InlineData(false, 14, 4)]
    [InlineData(true, 14, 4)]
    [InlineData(false, 40, 10)]
    [InlineData(true, 40, 10)]
    public async Task TheyPlayWhatTheyExileAndStopWhileALibraryIsLeft(bool client, int library, int exiles)
    {
        using var game = Table(library);
        var you = game.Alice;
        game.Place(you, "Aerial Caravan");
        for (var i = 0; i < 4; i++) { game.Place(you, "Island"); game.Place(you, "Mountain"); }
        for (var i = 0; i < 2; i++) game.Place(game.Bob, "Fog Bank");
        game.Bob.GainLife(500);
        game.SetAgent(you, Bot(you, client));
        var moves = game.Record<CardMovedEvent>();
        for (var turn = 1; turn <= 10; turn++)
        {
            await game.RunTurnAsync(you, turn * 2);
            await game.RunTurnAsync(game.Bob, turn * 2 + 1);
        }

        Assert.True(you.IsInGame);
        Assert.Equal(exiles, moves.Count(move => move.FromZone == ZoneType.Library && move.ToZone == ZoneType.Exile));
        Assert.Empty(you.Zones.Exile.CardsView);
        Assert.Equal(library - 10 - exiles, you.Zones.Library.Count);
    }

    [Theory]
    [InlineData(false, 6, false)]
    [InlineData(true, 6, false)]
    [InlineData(false, 12, true)]
    [InlineData(true, 12, true)]
    public async Task TheyHoldTheSpellThatWouldLeaveAlmostNoLibrary(bool client, int library, bool casts)
    {
        using var game = Table(library);
        var you = game.Alice;
        for (var i = 0; i < 4; i++) { game.Place(you, "Forest"); game.Place(you, "Mountain"); }
        var escape = game.Place(you, "Escape to the Wilds", ZoneType.Hand);
        game.SetAgent(you, Bot(you, client));
        await game.RunTurnAsync(you);

        Assert.Equal(casts ? ZoneType.Graveyard : ZoneType.Hand, escape.Zone);
    }

    // The land play is made already: the price and two mana more, or the ability waits.
    [Theory]
    [InlineData(false, 3, false)]
    [InlineData(true, 3, false)]
    [InlineData(false, 5, true)]
    [InlineData(true, 5, true)]
    public async Task TheyKeepManaForTheCardOfAThisTurnPermission(bool client, int islands, bool uses)
    {
        using var game = Table(20);
        var you = game.Alice;
        game.Place(you, "Aerial Caravan");
        for (var i = 0; i < islands; i++) game.Place(you, "Island");
        game.SetTurn(you);
        var wastes = (Permanent)game.Place(you, "Wastes", ZoneType.Hand);
        Assert.True(await game.ActAsync(you, new PriorityAction.PlayLand(wastes)));
        wastes.Tap();
        var action = await Bot(you, client).ChoosePriorityActionAsync(game.Context(you));

        if (uses) Assert.IsType<PriorityAction.ActivateAbility>(action);
        else Assert.IsType<PriorityAction.PassAction>(action);
    }

    [Theory]
    [InlineData(false, "Dark-Dweller Oracle", 1)]
    [InlineData(true, "Dark-Dweller Oracle", 1)]
    [InlineData(false, "Diversion Specialist", 1)]
    [InlineData(true, "Diversion Specialist", 1)]
    [InlineData(false, "Hedron Detonator", 0)]
    [InlineData(true, "Hedron Detonator", 0)]
    [InlineData(false, "Scion of Opulence", 1)]
    [InlineData(true, "Scion of Opulence", 1)]
    public async Task TheyGiveUpNothingWithTheirLastMana(bool client, string name, int mountains)
    {
        using var game = Table(20);
        var you = game.Alice;
        var source = (Permanent)game.Place(you, name);
        source.ClearSummoningSickness();
        for (var i = 0; i < 2; i++) game.Place(you, "Ornithopter");
        for (var i = 0; i < mountains; i++) game.Place(you, "Mountain");
        game.SetTurn(you);
        var wastes = (Permanent)game.Place(you, "Wastes", ZoneType.Hand);
        Assert.True(await game.ActAsync(you, new PriorityAction.PlayLand(wastes)));
        wastes.Tap();
        Assert.False(Majik.Core.Players.Agents.TreasureExileActivationPolicy.CanUseThisTurn(
            source.Abilities.OfType<ActivatedAbility>().Single(), game.Context(you)));

        Assert.IsType<PriorityAction.PassAction>(await Bot(you, client).ChoosePriorityActionAsync(game.Context(you)));
    }

    // The mana is spent as the turn before theirs ends, and the card is played with all their lands (CR 502.3, 513.1).
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheyUseAPermissionForTheNextTurnAtTheEndOfTheTurnBefore(bool client)
    {
        using var game = Table(20);
        var you = game.Alice;
        game.Place(you, "Cori Mountain Monastery");
        for (var i = 0; i < 4; i++) game.Place(you, "Mountain");
        game.Place(you, "Forest");
        for (var i = 0; i < 2; i++) game.Place(game.Bob, "Fog Bank");
        game.SetAgent(you, Bot(you, client));
        await game.RunTurnAsync(you, 2);
        Assert.Empty(you.Zones.Exile.CardsView);
        await game.RunTurnAsync(game.Bob, 3);
        var card = Assert.Single(you.Zones.Exile.CardsView);
        await game.RunTurnAsync(you, 4);

        Assert.NotEqual(ZoneType.Exile, card.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheyTakeTheCardTheirUntappedLandsWillPayFor(bool client)
    {
        using var game = new TestGame(new TestSeat(Deck: ["Ancestral Vision", "Craw Wurm", .. Enumerable.Repeat("Forest", 10)]));
        var you = game.Alice;
        var desk = game.Place(you, "Mishra's Research Desk");
        for (var i = 0; i < 7; i++) game.Place(you, "Forest");
        foreach (var land in you.Zones.Battlefield.CardsView.OfType<Land>().Skip(1)) land.Tap();
        game.SetAgent(you, Bot(you, client));
        Assert.True(await game.ActivateAsync(you, desk.Abilities.OfType<ActivatedAbility>().First()));
        await game.ResolveAsync();

        var taken = Assert.Single(you.Zones.Exile.CardsView.Cast<Card>(), card => card.RuntimeExileCastAllowedCaster == you);
        Assert.Equal("Craw Wurm", taken.Name);
    }
}
