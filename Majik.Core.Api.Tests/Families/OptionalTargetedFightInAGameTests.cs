using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class OptionalTargetedFightInAGameTests
{
    private const string Fixture = "Fight Witness";
    private const string Line = "When this creature enters, " + TargetedFightInstructionGame.OptionalFight + ".";

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ChoosesBothTargetsBeforeAskingWhetherTheyFight(int seats, bool accepts)
    {
        using var game = Table(seats);
        var mine = (Permanent)game.Place(game.Alice, "Craw Wurm");
        var theirs = (Permanent)game.Place(game.Players[^1], "Grizzly Bears");
        var hits = game.Record<DamageDealtEvent>();

        await Announce(game, [mine], [theirs]);
        Assert.Collection(game.Script(game.Alice).TargetRequestsSeen,
            first => Assert.Same(mine, Assert.Single(first.LegalCandidates)),
            second => Assert.Same(theirs, Assert.Single(second.LegalCandidates)));
        Assert.Empty(game.Script(game.Alice).YesNoAsked);
        game.Script(game.Alice).QueueYesNo(accepts);

        await game.ResolveAsync();

        Assert.Contains("Have Craw Wurm fight Grizzly Bears?", game.Script(game.Alice).YesNoAsked);
        Assert.Equal(accepts ? 2 : 0, mine.MarkedDamage);
        Assert.Equal(accepts ? ZoneType.Graveyard : ZoneType.Battlefield, theirs.Zone);
        Assert.Equal(accepts ? 2 : 0, hits.Count);
        Assert.All(hits, hit => Assert.NotEqual(DamageType.Combat, hit.DamageType));
    }

    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task MissingEitherRequiredTargetKeepsTheTriggerOffTheStack(int seats, bool noOwnCreature)
    {
        using var game = Table(seats);
        game.Place(noOwnCreature ? game.Bob : game.Alice, "Grizzly Bears");
        await Announce(game);

        Assert.Equal(0, game.Services.Stack.Count);
        await game.ResolveAsync();
        Assert.Empty(game.Script(game.Alice).YesNoAsked);
    }

    [Theory]
    [InlineData(2, "blink")]
    [InlineData(4, "control")]
    [InlineData(2, "type")]
    [InlineData(4, "both")]
    [InlineData(4, "concede")]
    public async Task IllegalTargetsNeverPromptForAFight(int seats, string change)
    {
        using var game = Table(seats);
        var mine = (Permanent)game.Place(game.Alice, "Craw Wurm");
        var theirs = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var fights = game.Record<KeywordActionEvent>();
        await Announce(game, [mine], [theirs]);
        Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        switch (change)
        {
            case "control":
                theirs.ChangeController(game.Alice);
                break;
            case "type":
                game.Services.Effects.Register(TypeEffects.NotACreature(mine));
                break;
            case "concede":
                using (game.Game.EnterScope()) game.Game.Leave(game.Bob, LeaveReason.Conceded);
                break;
            case "both":
                game.Leave(mine, ZoneType.Exile);
                game.Leave(theirs, ZoneType.Exile);
                break;
            default:
                game.Leave(theirs, ZoneType.Exile);
                game.MoveOntoBattlefield(game.Bob, theirs);
                break;
        }

        await game.ResolveAsync();

        Assert.Empty(game.Script(game.Alice).YesNoAsked);
        Assert.DoesNotContain(fights, action => action.Action == KeywordActionFamilies.Fight);
        Assert.Equal(0, mine.MarkedDamage);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SourceCanLeaveAndTheFightStillUsesDeathtouchAndLifelink(int seats)
    {
        using var game = Table(seats);
        var mine = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var theirs = (Permanent)game.Place(game.Bob, "Craw Wurm");
        game.Services.Effects.Register(AbilityEffects.Grant(mine, "Deathtouch"));
        game.Services.Effects.Register(AbilityEffects.Grant(theirs, "Lifelink"));
        var source = await Announce(game, [mine], [theirs]);
        game.Leave(source, ZoneType.Exile);
        game.Script(game.Alice).QueueYesNo(true);
        var life = game.Bob.LifeTotal;

        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, mine.Zone);
        Assert.Equal(ZoneType.Graveyard, theirs.Zone);
        Assert.Equal(life + 6, game.Bob.LifeTotal);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheNextInstructionGetsOriginalObjectRefsEvenIfEveryHitWasPrevented(int seats)
    {
        using var game = Table(seats);
        var mine = game.Place(game.Alice, new Creature("No Power", "", 0, 1));
        var theirs = game.Place(game.Bob, new Creature("Prevented", "", 2, 2));
        game.Services.Replacements.Register(new PreventNextNDamageToCreatureShield(mine, 2));
        var hits = game.Record<DamageDealtEvent>();
        var frame = Frame();
        var fight = Assert.IsType<EffectDef.Fight>(frame.Effect);
        var context = new EffectContext(new ResolutionContext(game.Alice, game.Script(game.Alice),
            game.Context(), [[mine], [theirs]]), null);

        game.Script(game.Alice).QueueYesNo(false);
        Assert.Empty(await fight.FightersAsync(context));
        game.Script(game.Alice).QueueYesNo(true);
        Assert.Equal(new[] { mine.Ref, theirs.Ref }, (await fight.FightersAsync(context)).ToArray());
        Assert.Empty(hits);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task CopiedTriggerForANewControllerAndAForkKeepTheirOwnChoices(int seats)
    {
        using var game = Table(seats);
        var mine = (Permanent)game.Place(game.Alice, "Craw Wurm");
        var theirs = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        var source = await Announce(game, [mine], [theirs]);
        var original = Assert.Single(game.Services.Stack.TargetableEntries().OfType<StackEntry>());
        var agent = new ScriptedAgent();
        agent.QueueTargets([theirs]);
        agent.QueueTargets([mine]);
        using (game.Game.EnterScope())
            await OntoTheStack.TryCopyTriggerAsync(game.Services.Stack, original, game.Bob, game.Services.EventBus,
                game.Context(game.Bob), Majik.Core.Decisions.AgentDecisions.Of(agent));

        source.ChangeController(game.Bob);
        var copy = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        Assert.Same(game.Bob, copy.Controller);
        Assert.Same(theirs, Assert.Single(copy.ChosenTargets[0]));
        Assert.Same(mine, Assert.Single(copy.ChosenTargets[1]));

        var fork = SandboxGame.From(game.Players, new Majik.Core.Random.GameRandom(17), player =>
        {
            var script = new ScriptedAgent { PlainAnswers = true };
            script.QueueYesNo(player.Id == game.Bob.Id);
            return script;
        }, liveStack: game.Services.Stack, cardRepo: game.Services.Cards);
        using (fork.Driver.Open())
            await fork.Driver.PriorityRoundAsync();
        Assert.Equal(ZoneType.Graveyard, ((Permanent)fork.State.CardMap[theirs.InstanceId]).Zone);
        Assert.Equal(ZoneType.Battlefield, theirs.Zone);

        game.Script(game.Bob).QueueYesNo(false);
        game.Script(game.Alice).QueueYesNo(false);
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Battlefield, theirs.Zone);
    }

    [Theory]
    [InlineData(2, "1R")]
    [InlineData(4, "1G")]
    public async Task AnotherTargetCanBeYoursButCannotBeTheFirstFighter(int seats, string mana)
    {
        using var game = Table(seats);
        var mine = (Permanent)game.Place(game.Alice, "Craw Wurm");
        var otherMine = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        var theirs = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        await ScenarioKit.Cast(game, game.Alice, "Pit Fight", mana, mine, otherMine);

        Assert.Collection(game.Script(game.Alice).TargetRequestsSeen,
            first => Assert.True(new HashSet<object> { mine, otherMine }.SetEquals(first.LegalCandidates)),
            second => Assert.True(new HashSet<object> { otherMine, theirs }.SetEquals(second.LegalCandidates)));

        await game.ResolveAsync();

        Assert.Equal(2, mine.MarkedDamage);
        Assert.Equal(ZoneType.Graveyard, otherMine.Zone);
        Assert.Equal(ZoneType.Battlefield, theirs.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task APrintedUpToOneTargetCanBeOmittedAtAnnouncement(int seats)
    {
        using var game = Table(seats);
        var mine = (Permanent)game.Place(game.Alice, "Craw Wurm");
        var theirs = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        game.Script(game.Alice).QueueTargets([mine]);
        game.Script(game.Alice).QueueTargets([]);
        game.Enter(game.Alice, "Yoshimaru, Scrappy Stray");
        await game.ResolveAsync();

        Assert.Collection(game.Script(game.Alice).TargetRequestsSeen,
            first => Assert.Equal(1, first.MinTargets),
            second => Assert.Equal(0, second.MinTargets));
        Assert.Empty(game.Script(game.Alice).YesNoAsked);
        Assert.Equal(0, mine.MarkedDamage);
        Assert.Equal(ZoneType.Battlefield, theirs.Zone);
    }

    [Fact]
    public async Task EachOfAHundredCandidatesPerSideAppearsInOneOfTwoTargetSlots()
    {
        using var game = Table(4);
        var mine = Enumerable.Range(0, 100).Select(_ => game.Place(game.Alice, "Craw Wurm")).ToArray();
        var theirs = Enumerable.Range(0, 100).Select(_ => game.Place(game.Players[^1], "Grizzly Bears")).ToArray();
        await Announce(game, [mine[^1]], [theirs[^1]]);
        game.Script(game.Alice).QueueYesNo(true);

        await game.ResolveAsync();

        Assert.Collection(game.Script(game.Alice).TargetRequestsSeen,
            first => Assert.True(mine.ToHashSet().SetEquals(first.LegalCandidates.Cast<Card>())),
            second => Assert.True(theirs.ToHashSet().SetEquals(second.LegalCandidates.Cast<Card>())));
        Assert.Equal(ZoneType.Graveyard, theirs[^1].Zone);
        Assert.Equal(2, ((Permanent)mine[^1]).MarkedDamage);
    }

    [Fact]
    public void Rank33CardStillRequiresTheDelayedDeathWatcher()
    {
        var card = EmbeddedCardRepository.Shared.GetByName("T'Pring, Never Parted")!;
        var printed = PrintedLines.Of(card).Single(line => line.Number == 1);
        Assert.Null(new TriggeredLineFamily().Read(card, printed));
    }

    [Theory]
    [InlineData(2, false, true)]
    [InlineData(2, true, false)]
    [InlineData(4, false, false)]
    [InlineData(4, true, true)]
    public async Task BothBotsAimForAGoodFightAndDeclineABadOne(int seats, bool clientBot, bool good)
    {
        using var game = Table(seats);
        var mine = (Permanent)game.Place(game.Alice, good ? "Craw Wurm" : "Grizzly Bears");
        var theirs = (Permanent)game.Place(game.Players[^1], good ? "Grizzly Bears" : "Craw Wurm");
        if (good)
        {
            game.Place(game.Alice, "Llanowar Elves");
            game.Place(game.Players[^1], "Wall of Stone");
        }
        IPlayerAgent bot = clientBot ? BotSeat.Create(game.Alice, "Midrange", seed: 3) : new HeuristicBotAgent();
        game.Script(game.Alice).OtherTargets = request =>
        {
            var before = StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
            var picks = bot.ChooseTargetsAsync(game.Context(game.Alice), request).GetAwaiter().GetResult();
            Assert.Equal(before, StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount));
            return picks;
        };

        await Announce(game);
        var trigger = Assert.IsType<TriggeredAbility>(game.Services.Stack.Top);
        Assert.Same(mine, Assert.Single(trigger.ChosenTargets[0]));
        Assert.Same(theirs, Assert.Single(trigger.ChosenTargets[1]));
        game.SetAgent(game.Alice, bot);
        await game.ResolveAsync();

        Assert.Equal(good ? ZoneType.Graveyard : ZoneType.Battlefield, theirs.Zone);
        Assert.Equal(good ? 2 : 0, mine.MarkedDamage);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ABotWithManyCreaturesAimsAnotherTargetCreatureAtAnOpponents(int seats, bool clientBot)
    {
        using var game = BotTurn(seats, clientBot);
        var mine = new[] { "Llanowar Elves", "Wall of Stone", "Hill Giant", "Craw Wurm", "Grizzly Bears" }
            .Select(name => (Permanent)game.Place(game.Alice, name)).ToArray();
        var theirs = game.Place(game.Players[^1], "Grizzly Bears");
        var fights = game.Record<KeywordActionEvent>();

        await game.RunTurnAsync(game.Alice);

        var fight = Assert.Single(fights, action => action.Action == KeywordActionFamilies.Fight);
        Assert.Contains(fight.Objects[0], mine);
        Assert.Same(theirs, fight.Objects[1]);
        Assert.Equal(ZoneType.Graveyard, theirs.Zone);
        Assert.All(mine, creature => Assert.Equal(ZoneType.Battlefield, creature.Zone));
    }

    [Theory]
    [InlineData(2, false, "Craw Wurm")]
    [InlineData(2, true, "Craw Wurm")]
    [InlineData(4, false, "Wall of Stone")]
    [InlineData(4, true, "Wall of Stone")]
    public async Task ABotKeepsAFightSpellWhileNoFightIsWorthIt(int seats, bool clientBot, string opposing)
    {
        using var game = BotTurn(seats, clientBot);
        game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Alice, "Grizzly Bears");
        game.Place(game.Players[^1], opposing);
        var fights = game.Record<KeywordActionEvent>();

        await game.RunTurnAsync(game.Alice);

        Assert.DoesNotContain(fights, action => action.Action == KeywordActionFamilies.Fight);
        Assert.Contains(game.Alice.Zones.Hand.CardsView, card => card.Name == "Pit Fight");
    }

    private static TestGame BotTurn(int seats, bool clientBot)
    {
        string[] deck = [.. Enumerable.Repeat("Forest", 4)];
        var game = seats == 2 ? new TestGame(new(Deck: deck), new(Deck: deck))
            : new TestGame(new(Deck: deck), new(Deck: deck), new(Deck: deck), dave: new(Deck: deck));
        game.Place(game.Alice, "Forest");
        game.Place(game.Alice, "Forest");
        game.Place(game.Alice, "Pit Fight", ZoneType.Hand);
        game.SetAgent(game.Alice, clientBot ? BotSeat.Create(game.Alice, "Midrange", seed: 3) : new HeuristicBotAgent());
        return game;
    }

    private static TestGame Table(int seats) => seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());

    private static TriggeredAbilityDef Frame()
    {
        var card = new CardEntity { Name = Fixture, TypeLine = "Creature — Human", Layout = "normal", OracleText = Line };
        return Assert.IsType<TriggeredAbilityDef>(Grammar.Engine.ReadLine<TriggeredAbilityDef>(Line, card, out _));
    }

    private static async Task<Permanent> Announce(TestGame game, params object[][] targets)
    {
        var frame = Frame();
        Assert.Equal(Line, Grammar.Engine.Start().Render(NodeKind.Ability, frame));
        var source = (Permanent)game.Enter(game.Alice, DefinitionBuild.Build(
            CardDefinition.Creature(Fixture, "{0}", 1, 4).WithAbility(frame).Build(), game.Alice));
        foreach (var picks in targets) game.Script(game.Alice).QueueTargets(picks);
        using (game.Game.EnterScope())
            await game.Services.Triggers.PutPendingTriggersOnStackAsync(game.Alice,
                game.Players.ToDictionary(player => player, player => (IPlayerAgent)game.Script(player)), game.Context());
        return source;
    }
}
