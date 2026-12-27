using Majik.Bot;
using Majik.Core.CardData.MDFCs;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Game.Casting;
using Majik.Core.Game.Offering;
using Majik.Core.Players.Agents;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CounterThenCastInAGameTests
{
    [Theory, InlineData(2), InlineData(4)]
    public async Task BothCastersPayTheirOwnMandatorySacrifice(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        var theirCreature = game.Place(game.Bob, "Llanowar Elves");
        var yourCreature = game.Place(game.Alice, "Grizzly Bears");
        game.Script(game.Bob).QueueChoice(candidates => [Assert.Single(candidates, candidate => candidate == theirCreature)]);
        var rites = await ScenarioKit.Cast(game, game.Bob, "Village Rites", "B");
        Assert.Equal(ZoneType.Graveyard, theirCreature.Zone);
        await CastSource(game, Assert.IsType<Spell>(game.Services.Stack.Top));

        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueChoice(candidates => [Assert.Single(candidates, candidate => candidate == yourCreature)]);
        await CounterAbilityGame.ResolveTop(game);
        var cast = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.Same(rites, cast.Card);
        Assert.Equal(0, cast.ManaSpent.Total);
        Assert.Equal(ZoneType.Graveyard, yourCreature.Zone);
    }

    [Fact]
    public async Task ANewCastChoosesNewModesAndTargets()
    {
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        var creature = game.Place(game.Alice, "Grizzly Bears");
        var artifact = game.Place(game.Bob, "Sol Ring");
        game.Script(game.Bob).QueueMode(0);
        await ScenarioKit.Cast(game, game.Bob, "Abrade", "1R", creature);
        await CastSource(game, Assert.IsType<Spell>(game.Services.Stack.Top));

        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueMode(1);
        game.Script(game.Alice).QueueTargets([artifact]);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, creature.Zone);
        Assert.Equal(ZoneType.Graveyard, artifact.Zone);
    }

    [Fact]
    public async Task TheCounteredAdventureCanBeCastAsItsPermanent()
    {
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        var card = game.Place(game.Bob, "Bonecrusher Giant", ZoneType.Hand);
        game.AddMana(game.Bob, "1R");
        game.Script(game.Bob).QueueTargets([game.Alice]);
        var way = FindWay(game, card, "Stomp");
        Assert.True(await game.ActAsync(game.Bob, new PriorityAction.CastSpell(card, [], AlternativeCost: way.Alternative)));
        await CastSource(game, Assert.IsType<Spell>(game.Services.Stack.Top));

        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueMode(0);
        await CounterAbilityGame.ResolveTop(game);
        var cast = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.Same(card, cast.Card);
        Assert.Equal(0, cast.ManaSpent.Total);
        await game.ResolveAsync();
        Assert.Contains(card, game.Alice.Zones.Battlefield.GetCards());
    }

    [Fact]
    public async Task TheNewCastCanChooseTheOtherHalfOfTheSplitCard()
    {
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        var land = Assert.IsAssignableFrom<Permanent>(game.Place(game.Bob, "Forest"));
        game.Place(game.Alice, "Island", ZoneType.Library);
        var card = game.Place(game.Bob, "Fire // Ice", ZoneType.Hand);
        game.AddMana(game.Bob, "1R");
        game.Script(game.Bob).QueueTargets([game.Alice]);
        var way = FindWay(game, card, "split-left");
        Assert.True(await game.ActAsync(game.Bob, new PriorityAction.CastSpell(card, [], AlternativeCost: way.Alternative)));
        await CastSource(game, Assert.IsType<Spell>(game.Services.Stack.Top));

        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueMode(1);
        game.Script(game.Alice).QueueTargets([land]);
        await CounterAbilityGame.ResolveTop(game);
        var cast = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.Same(card, cast.Card);
        Assert.Equal(0, cast.ManaSpent.Total);
        await game.ResolveAsync();
        Assert.True(land.IsTapped);
        Assert.Equal(ZoneType.Graveyard, card.Zone);
    }

    [Fact]
    public async Task TheCounteredBackFaceOffersTheWholeCard()
    {
        using var game = new TestGame();
        game.SetTurn(game.Bob);
        var card = game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand);
        card.MdfcState = new MdfcState(card.Name, "Fixture Back", MdfcFace.Spell("Fixture Back", "{R}", [CardType.Creature],
            _ => new Creature("Fixture Back", "{R}", 3, 3), (_, _, _, _) => CastDefinitions.PlainPermanent));
        game.AddMana(game.Bob, "R");
        Assert.True(await game.ActAsync(game.Bob, new PriorityAction.CastSpell(card, [], MdfcBackFace: true)));
        var back = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.NotSame(card, back.Card);
        await CastSource(game, back);

        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueMode(0);
        await CounterAbilityGame.ResolveTop(game);
        var cast = Assert.IsType<Spell>(game.Services.Stack.Top);
        Assert.Same(card, cast.Card);
        Assert.Equal(0, cast.ManaSpent.Total);
        await game.ResolveAsync();
        Assert.Contains(card, game.Alice.Zones.Battlefield.GetCards());
    }

    [Theory, InlineData(false), InlineData(true)]
    public async Task TheCommanderChoiceWaitsUntilTheTriggerFinishes(bool acceptCast)
    {
        var seat = new TestSeat(Deck: Enumerable.Repeat("Forest", 10).ToArray(),
            Commanders: ["Azusa, Lost but Seeking"]);
        using var game = new TestGame(seat, seat, format: GameFormat.Commander);
        game.SetTurn(game.Bob);
        var commander = game.CommandersOf(game.Bob).Single();
        game.AddMana(game.Bob, "2G");
        var permission = PlayPermissions.Casts(game.Bob, game.Players, game.Bob, 1).Single(cast => cast.Card == commander).Cost;
        Assert.True(await game.ActAsync(game.Bob, new PriorityAction.CastSpell(commander, [], AlternativeCost: permission)));
        await CastSource(game, Assert.IsType<Spell>(game.Services.Stack.Top));

        game.Script(game.Alice).OtherOptionalAnswer = () =>
        {
            Assert.Empty(game.Script(game.Bob).YesNoAsked);
            Assert.Equal(ZoneType.Exile, commander.Zone);
            return acceptCast;
        };
        await CounterAbilityGame.ResolveTop(game);
        Assert.Empty(game.Script(game.Bob).YesNoAsked);
        if (acceptCast)
        {
            Assert.Same(commander, Assert.IsType<Spell>(game.Services.Stack.Top).Card);
            Assert.Equal(ZoneType.Stack, commander.Zone);
        }
        else
        {
            game.Script(game.Bob).QueueYesNo(true);
            game.CheckStateBasedActions();
            Assert.Equal(ZoneType.Command, commander.Zone);
        }
    }

    [Theory, InlineData(false, false), InlineData(false, true), InlineData(true, false), InlineData(true, true)]
    public async Task BothBotsCounterTheOpponentAndJudgeTheNewCast(bool shippedBot, bool useful)
    {
        using var game = new TestGame();
        var you = game.Alice;
        var foe = game.Bob;
        game.SetTurn(foe);
        var bear = game.Place(you, "Grizzly Bears");
        var opponent = useful ? await ScenarioKit.Cast(game, foe, "Shock", "R", you)
            : await ScenarioKit.Cast(game, foe, "Murder", "1BB", bear);
        await ScenarioKit.Cast(game, you, "Dark Ritual", "B");
        var casts = game.Record<SpellCastEvent>();
        var countered = await EntryByABot(game, shippedBot);

        Assert.Same(opponent, countered);
        Assert.Equal(useful, casts.Any(cast => cast.Spell.Card == opponent && cast.Spell.Controller == you));
        Assert.Equal(useful ? ZoneType.Stack : ZoneType.Exile, opponent.Zone);
    }

    // The worse candidate is the older spell, so the first legal target is the wrong one.
    [Theory]
    [InlineData(false, "their own", 2), InlineData(false, "uncounterable", 2), InlineData(false, "cheaper", 4)]
    [InlineData(true, "their own", 2), InlineData(true, "uncounterable", 2), InlineData(true, "cheaper", 4)]
    public async Task BothBotsTakeTheBestOpposingSpellTheyCanCounter(bool shippedBot, string worse, int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var you = game.Alice;
        var foe = game.Players[^1];
        game.SetTurn(foe);
        var giant = game.Place(you, "Hill Giant");
        await (worse switch
        {
            "their own" => ScenarioKit.Cast(game, you, "Dark Ritual", "B"),
            "uncounterable" => ScenarioKit.Cast(game, foe, "Carnage Tyrant", "4GG"),
            _ => ScenarioKit.Cast(game, foe, "Shock", "R", you),
        });
        var best = await ScenarioKit.Cast(game, foe, "Murder", "1BB", giant);

        Assert.Same(best, await EntryByABot(game, shippedBot));
    }

    private static async Task<ICard> EntryByABot(TestGame game, bool shippedBot)
    {
        var you = game.Alice;
        await ScenarioKit.Cast(game, you, Dragon, "4UU");
        await CounterAbilityGame.ResolveTop(game);
        var bot = shippedBot ? BotSeat.Create(you, BotSeat.ConfigFor("fixture", 1)) : (IPlayerAgent)new HeuristicBotAgent();
        game.SetAgent(you, bot);
        var counters = game.Record<SpellCounteredEvent>();
        using var scope = game.Game.EnterScope();
        var agents = game.Players.ToDictionary(player => player, player => player == you ? bot : game.Script(player));
        var context = game.Context(you);
        await game.Services.Triggers.PutPendingTriggersOnStackAsync(context.ActivePlayer, agents, context);
        await game.Services.Resolver.ResolveTopAsync(game.Services.Stack, player => agents[player], context);
        return Assert.Single(counters).CounteredSpell.Card;
    }

    private static CastOption FindWay(TestGame game, Card card, string way)
    {
        using var scope = game.Game.EnterScope();
        return Assert.Single(CastOptions.Candidates(game.Bob, game.Context(game.Bob)),
            option => option.Card == card && (option.Id == way || option.Label.Contains(way, StringComparison.Ordinal)));
    }
}
