using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class PutIntoLibraryInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsUseJunktrollerOnlyForTheOpposingGraveyard(bool client)
    {
        using var table = TestGame.AtLeastSeats(4);
        using var game = WithCard("Junktroller");
        var you = game.Alice;
        var bot = Bot(you, client, seed: 29);
        game.SetAgent(you, bot);
        var source = (Permanent)game.Place(you, "Junktroller");
        source.ClearSummoningSickness();
        var yours = game.Place(you, "Opt", ZoneType.Graveyard);
        game.SetTurn(you, StepStateType.PreCombatMain);

        Assert.IsNotType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        var foe = game.Players.Last();
        var filler = game.Place(foe, "Grizzly Bears", ZoneType.Graveyard);
        var threat = game.Place(foe, "Lava Dart", ZoneType.Graveyard);
        game.Place(foe, "Forest", ZoneType.Library);
        var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(source, action.Ability.Source);
        Assert.True(await game.ActAsync(you, action));
        await game.ResolveAsync();

        Assert.Same(threat, foe.Zones.Library.GetCards().Last());
        Assert.Equal(ZoneType.Graveyard, filler.Zone);
        Assert.Equal(ZoneType.Graveyard, yours.Zone);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsRecoverTheirOwnCardWithNoxiousRevival(bool client)
    {
        using var table = TestGame.AtLeastSeats(4);
        using var game = new TestGame();
        var you = game.Alice;
        var bot = Bot(you, client, seed: 37);
        game.SetAgent(you, bot);
        game.SetTurn(you, StepStateType.PreCombatMain);
        var spell = game.Place(you, "Noxious Revival", ZoneType.Hand);
        var foe = game.Players.Last();
        var theirBest = game.Place(foe, "Colossal Dreadmaw", ZoneType.Graveyard);
        game.AddMana(you, "G");
        Assert.IsNotType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));

        var smaller = game.Place(you, "Opt", ZoneType.Graveyard);
        var best = game.Place(you, "Grizzly Bears", ZoneType.Graveyard);
        var action = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(spell, action.Card);
        Assert.True(await game.ActAsync(you, action));
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Library, best.Zone);
        Assert.Same(best, you.Zones.Library.GetCards().First());
        Assert.Equal(ZoneType.Graveyard, smaller.Zone);
        Assert.Equal(ZoneType.Graveyard, theirBest.Zone);
    }

    [Theory]
    [InlineData("Griptide", "3U", 17)]
    [InlineData("Time Ebb", "2U", 32)]
    public async Task LibraryRemovalResolvesInASeededFourBotGame(string name, string mana, int seed)
    {
        var deck = new TestSeat(Deck: Enumerable.Repeat("Island", 24).ToArray());
        using var game = new TestGame(deck, deck, deck, seed, dave: deck, playersGame: true);
        var you = game.Alice;
        var foe = game.Players.Last();
        var spell = game.Place(you, name, ZoneType.Hand);
        var threat = game.Place(foe, "Grizzly Bears");
        var caster = Bot(you, client: true, seed);
        foreach (var seat in game.Players)
            game.SetAgent(seat, seat == you ? caster : Bot(seat, client: false, seed));

        // The opening placement is a main-phase removal opportunity, with mana already available.
        game.SetTurn(you, StepStateType.PreCombatMain);
        foreach (var _ in mana) game.Place(you, "Island");
        game.AddMana(you, mana);
        var action = Assert.IsType<PriorityAction.CastSpell>(await caster.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(spell, action.Card);
        var moves = game.Record<Majik.Core.Events.CardMovedEvent>();
        Assert.True(await game.ActAsync(you, action));
        await game.PlayOnAsync(you, turn: 1, lastTurn: 5).WaitAsync(HangGuard.Bound);
        Assert.Contains(moves, move => move.Card == threat && move.ToZone == ZoneType.Library);
    }

    [Theory]
    [InlineData("Vedalken Dismisser", "5U", false)]
    [InlineData("Vedalken Dismisser", "5U", true)]
    [InlineData("Looming Hoverguard", "4UU", true)]
    public async Task TheBotWaitsWithAnEntryThatCouldOnlyTakeItsOwn(string name, string mana, bool theirs)
    {
        using var game = WithCard(name);
        var you = game.Alice;
        var bot = Bot(you, client: true, seed: 5);
        game.SetAgent(you, bot);
        game.SetTurn(you, StepStateType.PreCombatMain);
        var entrant = game.Place(you, name, ZoneType.Hand);
        Card[] own = [game.Place(you, "Hill Giant"), game.Place(you, "Howling Mine")];
        game.AddMana(you, mana);
        Assert.IsNotType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));

        if (!theirs) return;
        Card[] others = [game.Place(game.Bob, "Hill Giant"), game.Place(game.Bob, "Howling Mine")];
        var action = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.True(await game.ActAsync(you, action));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, entrant.Zone);
        Assert.All(own, card => Assert.Equal(ZoneType.Battlefield, card.Zone));
        Assert.Single(others, card => card.Zone == ZoneType.Library);
    }

    // CR 400.3, 603.5: the ability's controller decides about a card that goes to its owner's library.
    [Theory]
    [InlineData("Avenging Angel", false, 0)]
    [InlineData("Avenging Angel", true, null)]
    [InlineData("Arashin Sovereign", false, 0)]
    [InlineData("Arashin Sovereign", true, 2)]
    [InlineData("Angel of Fury", false, -1)]
    public async Task BothBotsPutTheirOwnDeadCreatureOnTopAndNeverAnOpponents(string name, bool stolen, int? place)
    {
        foreach (var client in new[] { false, true })
        {
            using var game = WithCard(name);
            var you = game.Alice;
            game.SetAgent(you, Bot(you, client, seed: 5));
            var owner = stolen ? game.Bob : you;
            var creature = (Permanent)game.Place(owner, name);
            for (var i = 0; i < 2; i++) game.Place(owner, "Forest", ZoneType.Library);
            if (stolen) creature.ChangeController(you);
            game.Leave(creature, ZoneType.Graveyard);
            await game.ResolveAsync();

            Assert.Equal(place is null ? ZoneType.Graveyard : ZoneType.Library, creature.Zone);
            if (place is >= 0 and var index) Assert.Same(creature, owner.Zones.Library.GetCards().ElementAt(index));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BothBotsDeclineToPutTheirOwnGraveyardCardOnTheBottom(bool client)
    {
        using var game = WithCard("Nantuko Tracer");
        var you = game.Alice;
        game.SetAgent(you, Bot(you, client, seed: 5));
        var card = game.Place(you, "Serra Angel", ZoneType.Graveyard);
        game.Enter(you, "Nantuko Tracer");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, card.Zone);
    }

    private static IPlayerAgent Bot(Player player, bool client, int seed) => client
        ? new BotPlayerAgent(player, new BotConfig("Default", RandomSeed: seed, Strategy: "heuristic"))
        : new HeuristicBotAgent();
}
