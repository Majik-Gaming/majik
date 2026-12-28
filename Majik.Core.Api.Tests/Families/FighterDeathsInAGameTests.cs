using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class FighterDeathsInAGameTests
{
    internal const string CardName = "T'Pring, Never Parted";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(CardName, 1)]
    public async Task BothFightersDyingTogetherGiveSeparateDraws(int seats)
    {
        using var game = Table(seats, playersGame: true);
        game.SetTurn(game.Alice);
        var mine = game.Place(game.Alice, "Grizzly Bears");
        var theirs = game.Place(game.Players.Last(seat => seat != game.Alice), "Grizzly Bears");
        var draws = game.Record<CardDrawnEvent>();
        var firings = game.Record<TriggeredAbilityTriggeredEvent>();
        QueueFight(game, mine, theirs);
        var source = (Permanent)game.Place(game.Alice, CardName, ZoneType.Hand);
        game.AddMana(game.Alice, "3GU");
        Assert.True(await game.CastAsync(game.Alice, source), string.Join("; ", game.Script(game.Alice).ActionsReversed));
        await game.ResolveAsync();

        Assert.True(source.IsPresentOnBattlefield);
        Assert.Equal((3, 3), (source.GetEffectivePower(), source.GetEffectiveToughness()));
        Assert.Equal(ZoneType.Graveyard, mine.Zone);
        Assert.Equal(ZoneType.Graveyard, theirs.Zone);
        Assert.Collection(draws, draw => Assert.Same(game.Alice, draw.Player), draw => Assert.Same(game.Alice, draw.Player));
        Assert.Equal(2, firings.Count(firing => firing.Ability is RepeatingDelayedTriggeredAbility));
    }

    [Theory]
    [InlineData(2, "graveyard", 1)]
    [InlineData(4, "graveyard", 1)]
    [InlineData(2, "prevented", 1)]
    [InlineData(4, "prevented", 1)]
    [InlineData(2, "blink", 0)]
    [InlineData(4, "blink", 0)]
    [InlineData(2, "exile", 0)]
    [InlineData(4, "exile", 0)]
    [InlineData(2, "decline", 0)]
    [InlineData(4, "decline", 0)]
    [InlineData(2, "invalid", 0)]
    [InlineData(4, "invalid", 0)]
    [SecondEffectCase]
    public async Task AWatchFollowsTheOriginalObjectForThisTurn(int seats, string path, int count)
    {
        using var game = Table(seats);
        var mine = game.Place(game.Alice, new Creature("First fighter", "", 0, 3));
        var theirs = game.Place(game.Players[^1], new Creature("Other fighter", "", 0, 3));
        if (path == "prevented")
        {
            game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(theirs, 2, 0));
            game.Services.Replacements.Register(new PreventNextNDamageToCreatureShield(mine, 2));
        }
        var source = await Announce(game, mine, theirs, accepts: path != "decline");
        if (path == "invalid") game.Leave(mine, ZoneType.Exile);
        source.ChangeController(game.Bob);
        if (seats == 4) game.Leave(source, ZoneType.Exile);
        await game.ResolveAsync();

        if (source.IsPresentOnBattlefield) game.Leave(source, ZoneType.Exile);
        var unrelated = game.Place(game.Bob, "Grizzly Bears");
        game.Leave(unrelated, ZoneType.Graveyard);
        if (path == "blink")
        {
            game.Leave(theirs, ZoneType.Exile);
            game.MoveOntoBattlefield(game.Players[^1], theirs);
        }
        if (path == "exile") game.Enter(game.Bob, "Rest in Peace");
        theirs.ChangeController(game.Alice);
        game.Services.Effects.Register(TypeEffects.NotACreature(theirs));
        Assert.True(await Fx.SacrificeAsync(theirs, ResolutionContext.For(game.Alice, game.Script(game.Alice),
            game.Context(), chosenTargets: null)));
        await game.ResolveAsync();

        Assert.Equal(path == "exile" ? ZoneType.Exile : ZoneType.Graveyard, theirs.Zone);
        Assert.Equal(count, game.Alice.Zones.Hand.Count);
        Assert.Empty(game.Bob.Zones.Hand.GetCards());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CleanupEndsTheWatchBeforeTheNextStateCheck(int seats)
    {
        using var game = Table(seats);
        var mine = game.Place(game.Alice, new Creature("Fighter", "", 0, 3));
        var theirs = game.Place(game.Bob, new Creature("Temporary fighter", "", 0, 0));
        game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(theirs, 0, 1));
        await Announce(game, mine, theirs);
        await game.ResolveAsync();
        Assert.True(theirs.IsPresentOnBattlefield);
        game.Place(game.Bob, "Forest", ZoneType.Library);

        await game.RunTurnAsync(game.Bob);

        Assert.Equal(ZoneType.Graveyard, theirs.Zone);
        Assert.Empty(game.Alice.Zones.Hand.GetCards());
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ACopyMakesItsOwnWatchAndTheForkKeepsIt(int seats, bool anotherController)
    {
        using var game = Table(seats);
        var mine = game.Place(game.Alice, new Creature("Fighter", "", 0, 3));
        var theirs = game.Place(game.Bob, new Creature("Other fighter", "", 0, 3));
        await Announce(game, mine, theirs);
        var original = Assert.Single(game.Services.Stack.TargetableEntries().OfType<StackEntry>());
        var copier = anotherController ? game.Bob : game.Alice;
        Majik.Core.Decisions.IDecisions? retarget = null;
        if (anotherController)
        {
            var choices = new ScriptedAgent();
            choices.QueueTargets([theirs]);
            choices.QueueTargets([mine]);
            retarget = Majik.Core.Decisions.AgentDecisions.Of(choices);
            game.Place(game.Bob, "Forest", ZoneType.Library);
        }
        using (game.Game.EnterScope())
            Assert.NotNull(await OntoTheStack.TryCopyTriggerAsync(game.Services.Stack, original, copier,
                game.Services.EventBus, game.Context(copier), retarget));
        game.Script(copier).QueueYesNo(true);
        await game.ResolveAsync();

        var fork = SandboxGame.From(game.Players, new GameRandom(7), _ => new ScriptedAgent { PlainAnswers = true },
            liveStack: game.Services.Stack, cardRepo: game.Services.Cards);
        using (fork.Driver.Open())
        {
            var forked = fork.State.CardMap[theirs.InstanceId];
            var alice = fork.State.CardMap[mine.InstanceId].Owner!;
            var bob = forked.Owner!;
            await bob.Game!.Services.Zones.MoveCardAsync(forked, ZoneType.Battlefield, ZoneType.Graveyard,
                ResolutionContext.For(bob, null, null, chosenTargets: null));
            await fork.Driver.PriorityRoundAsync();
            Assert.Equal(anotherController ? 1 : 2, alice.Zones.Hand.Count);
            Assert.Equal(anotherController ? 1 : 0, bob.Zones.Hand.Count);
        }
        Assert.True(theirs.IsPresentOnBattlefield);
        Assert.Empty(game.Alice.Zones.Hand.GetCards());

        game.Leave(theirs, ZoneType.Graveyard);
        await game.ResolveAsync();
        Assert.Equal(anotherController ? 1 : 2, game.Alice.Zones.Hand.Count);
        Assert.Equal(anotherController ? 1 : 0, game.Bob.Zones.Hand.Count);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task ATokenAndACommanderBothDieForTheWatch(int seats, bool returnCommander)
    {
        using var game = Table(seats);
        var mine = game.Place(game.Alice, new Creature("Token fighter", "", 2, 2) { IsToken = true });
        var theirs = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Game.Commanders.Designate(theirs, game.Bob, cards: null);
        var moves = game.Record<CardMovedEvent>();
        game.Script(game.Bob).QueueYesNo(returnCommander);
        QueueFight(game, mine, theirs);
        game.Enter(game.Alice, CardName);
        await game.ResolveAsync();

        Assert.Contains(moves, move => move.Card == mine && move.ToZone == ZoneType.Graveyard);
        Assert.Contains(moves, move => move.Card == theirs && move.ToZone == ZoneType.Graveyard);
        Assert.Equal(returnCommander ? ZoneType.Command : ZoneType.Graveyard, theirs.Zone);
        Assert.Equal(2, game.Alice.Zones.Hand.Count);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task EachDelayedDrawUsesTheOrdinaryDrawReplacement(int seats)
    {
        using var game = Table(seats);
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Island", ZoneType.Library);
        var imp = game.Place(game.Alice, "Stinkweed Imp", ZoneType.Graveyard);
        var draws = game.Record<CardDrawnEvent>();
        var mine = game.Place(game.Alice, "Grizzly Bears");
        var theirs = game.Place(game.Bob, "Grizzly Bears");
        QueueFight(game, mine, theirs);
        game.Script(game.Alice).QueueYesNo(true);
        game.Enter(game.Alice, CardName);
        await game.ResolveAsync();

        Assert.Same(game.Alice, Assert.Single(draws).Player);
        Assert.Equal(ZoneType.Hand, imp.Zone);
        Assert.Equal(1, game.Alice.Zones.Library.Count);
    }

    [Fact]
    public async Task ADepartedWatchControllerGetsNoTrigger()
    {
        using var game = Table(4);
        var mine = game.Place(game.Alice, new Creature("Fighter", "", 0, 3));
        var theirs = game.Place(game.Bob, new Creature("Other fighter", "", 0, 3));
        await Announce(game, mine, theirs);
        await game.ResolveAsync();
        var fired = game.Record<TriggeredAbilityTriggeredEvent>();

        using (game.Game.EnterScope()) game.Game.Leave(game.Alice, LeaveReason.Conceded);
        game.Leave(theirs, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Empty(fired);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BotsAcceptAnEvenFightForTheTwoCards(int seats, bool clientBot)
    {
        using var game = Table(seats);
        var mine = game.Place(game.Alice, "Grizzly Bears");
        var theirs = game.Place(game.Players.Last(seat => seat != game.Alice), "Grizzly Bears");
        var draws = game.Record<CardDrawnEvent>();
        game.Enter(game.Alice, CardName);
        IPlayerAgent bot = clientBot ? BotSeat.Create(game.Alice, "Midrange", seed: 3) : new HeuristicBotAgent();
        game.SetAgent(game.Alice, bot);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, mine.Zone);
        Assert.Equal(ZoneType.Graveyard, theirs.Zone);
        Assert.Equal(2, draws.Count(draw => draw.Player == game.Alice));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public async Task EachWatchedDeathSuppliesItsOwnLastKnownPower(int watched)
    {
        using var game = Table(4);
        var bodies = Enumerable.Range(0, watched + 1)
            .Select(index => (Permanent)game.Place(game.Bob, new Creature($"Body {index}", "", 1, 3))).ToArray();
        var source = game.Place(game.Alice, "Grizzly Bears");
        var context = new EffectContext(ResolutionContext.For(game.Alice, game.Script(game.Alice), game.Context(),
            chosenTargets: null), source);
        var about = About.Watching(bodies.Take(watched).Select(body => new TriggeringObject(body, body.Ref)));
        new WatchDeathsThisTurn(new EffectDef.GainLife(new QuantityDef.TriggeringCreaturePower()), SaysWhenever: false)
            .Register(context, about, "that creature");

        var life = game.Alice.LifeTotal;
        for (var index = 0; index < bodies.Length; index++)
        {
            var body = bodies[index];
            game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(body, index % 3, 0));
            game.Leave(body, ZoneType.Graveyard);
        }
        await game.ResolveAsync();

        Assert.Equal(life + Enumerable.Range(0, watched).Sum(index => 1 + index % 3), game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DeathsAtTheSameMomentEachFireWithTheirOwnObjectAndAForkKeepsTheWaitingFirings(int seats)
    {
        using var game = Table(seats);
        var bodies = Enumerable.Range(1, 3)
            .Select(power => (Permanent)game.Place(game.Bob, new Creature($"Body {power}", "", power, 3))).ToArray();
        var source = game.Place(game.Alice, "Grizzly Bears");
        new WatchDeathsThisTurn(new EffectDef.GainLife(new QuantityDef.TriggeringCreaturePower())).Register(
            new EffectContext(ResolutionContext.For(game.Alice, game.Script(game.Alice), game.Context(), chosenTargets: null), source),
            About.Watching(bodies.Select(body => new TriggeringObject(body, body.Ref))), "that creature");
        var fired = game.Record<TriggeredAbilityTriggeredEvent>();
        var life = game.Alice.LifeTotal;

        // CR 603.2c, 704.3: one state check puts all three into the graveyard together.
        foreach (var body in bodies) game.Services.Effects.Register(PtEffects.PumpUntilEndOfTurn(body, 0, -3));
        game.CheckStateBasedActions();
        Assert.Equal(3, fired.Count);
        Assert.Equal(3, game.Services.Triggers.PendingCount);

        var fork = SandboxGame.From(game.Players, new GameRandom(7), _ => new ScriptedAgent { PlainAnswers = true },
            liveStack: game.Services.Stack, cardRepo: game.Services.Cards);
        using (fork.Driver.Open())
        {
            await fork.Driver.PriorityRoundAsync();
            Assert.Equal(life + 6, fork.State.CardMap[source.InstanceId].Owner!.LifeTotal);
        }

        Assert.Equal(life, game.Alice.LifeTotal);
        await game.ResolveAsync();
        Assert.Equal(life + 6, game.Alice.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AFighterThatPhasedOutAndInIsStillWatchedAfterTheSourceDied(int seats)
    {
        using var game = Table(seats);
        var mine = game.Place(game.Alice, new Creature("Fighter", "", 0, 3));
        var theirs = (Permanent)game.Place(game.Players[^1], new Creature("Other fighter", "", 0, 3));
        var source = await Announce(game, mine, theirs);
        await game.ResolveAsync();
        game.Leave(source, ZoneType.Graveyard);
        Assert.Equal(0, game.Services.Triggers.PendingCount);

        // CR 702.26d: phasing makes no new object.
        theirs.SetPhasedStatus(new(game.Players[^1].Id));
        theirs.SetPhasedStatus(null);
        var fired = game.Record<TriggeredAbilityTriggeredEvent>();
        game.Leave(theirs, ZoneType.Graveyard);
        await game.ResolveAsync();

        Assert.Equal(1, game.Alice.Zones.Hand.Count);
        Assert.Equal($"{CardName}: Whenever a creature that fought this way dies this turn",
            Assert.Single(((TriggeredAbility)Assert.Single(fired).Ability).Effects).Description);
    }

    private static TestGame Table(int seats, bool playersGame = false)
    {
        TestSeat you = new(Deck: ["Forest", "Island", "Forest", "Island"]);
        return seats == 2 ? new TestGame(you, playersGame: playersGame) :
            new TestGame(you, carol: new(), dave: new(), playersGame: playersGame);
    }

    private static void QueueFight(TestGame game, Card mine, Card theirs, bool accepts = true)
    {
        game.Script(game.Alice).QueueTargets([mine]);
        game.Script(game.Alice).QueueTargets([theirs]);
        game.Script(game.Alice).QueueYesNo(accepts);
    }

    private static async Task<Permanent> Announce(TestGame game, Card mine, Card theirs, bool accepts = true)
    {
        QueueFight(game, mine, theirs, accepts);
        var source = (Permanent)game.Enter(game.Alice, CardName);
        using (game.Game.EnterScope())
            await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
                game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
        return source;
    }
}
