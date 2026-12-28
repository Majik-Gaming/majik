using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class PairedDrawInAGameTests
{
    [Theory]
    [InlineData(false, 1, 1, false)]
    [InlineData(true, 1, 1, false)]
    [InlineData(false, 5, 5, false)]
    [InlineData(true, 5, 5, false)]
    [InlineData(false, 5, 1, true)]
    [InlineData(true, 5, 1, true)]
    public async Task BotsAvoidDeckingThemselvesAndGivingTheBetterDrawButTakeTheWin(
        bool clientBot, int ownLibrary, int otherLibrary, bool activate)
    {
        using var game = new TestGame();
        Stock(game, game.Alice, ownLibrary);
        Stock(game, game.Bob, otherLibrary);
        var riker = (Permanent)game.Place(game.Alice, "Commander William Riker");
        game.Place(game.Alice, "Island", ZoneType.Hand);
        game.Place(game.Alice, "Island", ZoneType.Hand);
        game.Place(game.Bob, "Island");
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "U");
        game.SetAgent(game.Alice, Bot(game, clientBot));
        var draws = game.Record<CardDrawnEvent>();

        await game.ResolveAsync();
        var result = await game.PlayOnAsync(game.Alice, turn: 1, lastTurn: 1);

        Assert.Equal(activate, riker.IsTapped && draws.Count > 0);
        Assert.Equal(activate, game.Bob.HasLost);
        Assert.False(game.Alice.HasLost);
        if (activate) Assert.Same(game.Alice, result.Winner);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AtFourSeatsBothBotsGiveTheDrawToTheOpponentWhoCanUseItLeast(bool clientBot)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var dave = game.Players[^1];
        foreach (var player in game.Players) Stock(game, player, 8);
        for (var i = 0; i < 6; i++) game.Place(dave, "Island", ZoneType.Hand);
        foreach (var player in new[] { game.Alice, game.Bob, game.Carol })
        {
            game.Place(player, "Island");
            game.Place(player, "Mountain");
            game.Place(player, "Forest");
        }
        game.Place(game.Alice, "Commander William Riker");
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "U");
        game.SetAgent(game.Alice, Bot(game, clientBot));
        var draws = game.Record<CardDrawnEvent>();

        await game.ResolveAsync();

        Assert.Equal([game.Alice, game.Alice, dave, dave], draws.Select(draw => draw.Player));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsTakeTheDrawWhenTheOpponentCannotDrawAgain(bool clientBot)
    {
        using var game = new TestGame();
        Stock(game, game.Alice, 5);
        Stock(game, game.Bob, 5);
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Commander William Riker");
        await game.EnterAsync(game.Alice, "Narset, Parter of Veils");
        var spell = game.Place(game.Bob, "Reach Through Mists", ZoneType.Hand);
        game.AddMana(game.Bob, "U");
        Assert.True(await game.CastAsync(game.Bob, spell));
        await game.ResolveAsync();
        Assert.Equal(1, game.Bob.CardsDrawnThisTurn);

        game.AddMana(game.Alice, "U");
        game.SetAgent(game.Alice, Bot(game, clientBot));
        var draws = game.Record<CardDrawnEvent>();
        await game.ResolveAsync();

        Assert.Equal([game.Alice, game.Alice], draws.Select(draw => draw.Player));
    }

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task NoBotHandsTheGameToAnOpponentWhoWinsByDrawingFromAnEmptyLibrary(bool clientBot, int seats)
    {
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());
        foreach (var player in game.Players)
        {
            if (player != game.Bob) Stock(game, player, 8);
            for (var i = 0; i < 3; i++) game.Place(player, "Island");
        }
        for (var i = 0; i < 5; i++) game.Place(game.Bob, "Island", ZoneType.Hand);
        await game.EnterAsync(game.Bob, "Laboratory Maniac");
        game.Place(game.Alice, "Commander William Riker");
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "U");
        game.SetAgent(game.Alice, Bot(game, clientBot));
        var draws = game.Record<CardDrawnEvent>();

        await game.ResolveAsync();

        // CR 104.2b, 614.11: by the hand and the lands alone Bob is the one to give the cards to.
        Assert.False(game.Alice.HasLost);
        Assert.DoesNotContain(draws, draw => draw.Player == game.Bob);
        Assert.Equal(seats == 2 ? 0 : 4, draws.Count);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task ASpellAndAModeNameTheSameOpponentAsTheActivation(bool clientBot, bool modal)
    {
        using var game = new TestGame(carol: new(), dave: new());
        var dave = game.Players[^1];
        foreach (var player in game.Players)
        {
            Stock(game, player, 8);
            for (var i = 0; i < 3; i++) game.Place(player, "Island");
        }
        for (var i = 0; i < 6; i++) game.Place(dave, "Island", ZoneType.Hand);
        // The biggest threat, and the one with the mana to use the cards.
        for (var i = 0; i < 6; i++) game.Place(game.Bob, "Grizzly Bears");
        for (var i = 0; i < 6; i++) game.Place(game.Bob, "Island");
        var spell = modal ? DrawMode(game).Spell : game.Place(game.Alice, "Secret Rendezvous", ZoneType.Hand);
        game.SetTurn(game.Alice);
        game.AddMana(game.Alice, "WWUU");
        var bot = Bot(game, clientBot);
        if (modal) game.Script(game.Alice).QueueMode(1);
        IReadOnlyList<object>? chosen = null;
        game.Script(game.Alice).OtherTargets = request =>
            chosen = bot.ChooseTargetsAsync(game.Context(game.Alice), request).GetAwaiter().GetResult();

        Assert.True(await game.ActAsync(game.Alice, new PriorityAction.CastSpell(spell, [])));

        Assert.Same(dave, Assert.Single(chosen!));
    }

    public enum PendingDraw { Activation, Spell, Triggers }

    [Theory]
    [InlineData(false, PendingDraw.Activation)]
    [InlineData(true, PendingDraw.Activation)]
    [InlineData(false, PendingDraw.Spell)]
    [InlineData(true, PendingDraw.Spell)]
    [InlineData(false, PendingDraw.Triggers)]
    [InlineData(true, PendingDraw.Triggers)]
    public async Task BothBotsAllowAnAlreadyAnnouncedDrawToResolveBeforeSpendingItsCards(bool clientBot, PendingDraw pending)
    {
        using var game = new TestGame();
        Stock(game, game.Alice, 3);
        Stock(game, game.Bob, 8);
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Island");
        for (var i = 0; i < 4; i++) game.Place(game.Bob, "Island", ZoneType.Hand);
        var riker = (Permanent)game.Place(game.Alice, "Commander William Riker");
        if (pending == PendingDraw.Spell)
        {
            var spell = game.Place(game.Alice, "Inspiration", ZoneType.Hand);
            game.AddMana(game.Alice, "UUUU");
            Assert.True(await game.CastAsync(game.Alice, spell, game.Alice));
        }
        else if (pending == PendingDraw.Triggers)
        {
            await game.EnterAsync(game.Alice, "Spirited Companion");
            await game.EnterAsync(game.Alice, "Spirited Companion");
        }
        else
        {
            var princess = (Permanent)game.Place(game.Alice, "Princess Irulan Corrino");
            princess.ClearSummoningSickness();
            Assert.True(await game.ActivateAsync(game.Alice, Assert.Single(princess.Abilities.OfType<ActivatedAbility>()), game.Bob));
        }

        game.AddMana(game.Alice, "U");
        game.SetAgent(game.Alice, Bot(game, clientBot));
        var draws = game.Record<CardDrawnEvent>();
        await game.ResolveAsync();

        Assert.Equal(pending == PendingDraw.Activation ? [game.Alice, game.Alice, game.Bob, game.Bob] : [game.Alice, game.Alice],
            draws.Select(draw => draw.Player));
        Assert.False(game.Alice.HasLost);
        Assert.False(riker.IsTapped);
    }

    private static IPlayerAgent Bot(TestGame game, bool clientBot) => clientBot
        ? new BotPlayerAgent(game.Alice, new BotConfig("Default", Strategy: "heuristic", RandomSeed: 1))
        : new HeuristicBotAgent();
}
