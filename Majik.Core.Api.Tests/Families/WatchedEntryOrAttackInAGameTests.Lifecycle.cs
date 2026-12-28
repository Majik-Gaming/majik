using Majik.Core.Abilities;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class WatchedEntryOrAttackInAGameTests
{
    private const string Isamaru = "Isamaru, Hound of Konda";
    private const string Yargle = "Yargle, Glutton of Urborg";

    // CR 903.3, 903.3d. Control is measured at the event, and ownership and copiable values cannot give this designation.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [SecondEffectCase]
    public async Task AStolenCommanderQualifiesAndAKnownCopyDoesNot(int seats)
    {
        using var game = CommanderTable(seats, ["Forest", "Island"]);
        var source = game.Place(game.Alice, Janice);
        var ours = (Permanent)game.CommandersOf(game.Alice).Single();
        var stolen = (Permanent)game.CommandersOf(game.Bob).Single();
        Enter(game, ours, game.Bob);
        Assert.Equal(0, game.Services.Triggers.PendingCount);

        Enter(game, stolen, game.Alice);
        Assert.Equal(1, game.Services.Triggers.PendingCount);
        stolen.ChangeController(game.Bob);
        var copy = Assert.Single(TokenFactory.CreateCopies(stolen, game.Alice, 1, game.Services.Zones));
        Assert.False(game.Game.Commanders.IsCommander(copy));
        Assert.Equal(1, game.Services.Triggers.PendingCount);

        await game.ResolveAsync();
        Assert.Equal(0, Count((Permanent)source));
        Assert.Equal(0, Count(ours));
        Assert.Equal(0, Count(copy));
        Assert.Equal(1, Count(stolen));
        Assert.Contains(game.Alice.Zones.Battlefield.CardsView, land => land.Name == "Forest");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SimultaneousEntriesAndDeclarationsEachNameTheirOwnCommander(int seats)
    {
        using var game = CommanderTable(seats, ["Forest", "Island", "Plains", "Swamp", "Mountain", "Forest"]);
        var source = (Permanent)game.Place(game.Alice, Janice);
        var ready = new[] { (Permanent)game.CommandersOf(game.Alice).Single(), (Permanent)game.CommandersOf(game.Bob).Single() };
        var placements = game.Record<CounterAddedEvent>();
        using (game.Services.Zones.Simultaneously())
            foreach (var commander in ready) Enter(game, commander, game.Alice);
        Assert.Equal(2, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();

        Assert.All(ready, commander =>
        {
            Assert.Equal(1, Count(commander));
            commander.ClearSummoningSickness();
        });
        game.Script(game.Alice).QueueAttackers(new CombatPlan([.. ready.Select(commander => new AttackerDeclaration(commander, game.Bob))]));
        await game.RunTurnAsync(game.Alice);

        Assert.All(ready, commander => Assert.Equal(2, Count(commander)));
        Assert.Equal(4, placements.Count);
        Assert.Equal(0, Count(source));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task PuttingACommanderInAttackingIsOnlyOneEntry(int seats)
    {
        using var game = CommanderTable(seats, ["Forest", "Island"]);
        game.Place(game.Alice, Janice);
        var commander = (Permanent)game.CommandersOf(game.Alice).Single();
        LiveAttack.Begin(game.Alice);
        var context = ResolutionContext.For(game.Alice, game.Script(game.Alice), game.Context(game.Alice), chosenTargets: null);
        await EntersAttacking.PutAsync(context, commander, ZoneType.Command, game.Alice, tapped: true, defender: game.Bob);
        Assert.Same(game.Bob, LiveAttack.DefenderOf(commander));
        Assert.Equal(1, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();

        Assert.Equal(1, Count(commander));
        Assert.Equal("Island", Assert.Single(game.Alice.Zones.Library.CardsView).Name);
    }

    [Theory]
    [InlineData(2, "Parhelion II")]
    [InlineData(4, "Parhelion II")]
    [InlineData(2, "U.S.S. Discovery, at Black Alert")]
    [InlineData(4, "U.S.S. Discovery, at Black Alert")]
    public async Task AnUncrewedVehicleOrUnstationedSpacecraftCommanderQualifiesOnEntry(int seats, string name)
    {
        using var game = CommanderTable(seats, ["Forest"], name);
        game.Place(game.Alice, Janice);
        var commander = (Permanent)game.CommandersOf(game.Alice).Single();
        Enter(game, commander, game.Alice);
        Assert.False(commander.IsEffectivelyCreature());
        await game.ResolveAsync();

        Assert.Equal(1, Count(commander));
        Assert.Empty(game.Alice.Zones.Library.CardsView);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACommanderVehicleAlsoTriggersWhenDeclaredAfterCrew(int seats)
    {
        using var game = CommanderTable(seats, ["Forest", "Island", "Swamp", "Mountain", "Forest", "Island"], "The Regalia");
        var source = (Permanent)game.Place(game.Alice, Janice);
        var vehicle = (Permanent)game.CommandersOf(game.Alice).Single();
        Enter(game, vehicle, game.Alice);
        Assert.False(vehicle.IsEffectivelyCreature());
        await game.ResolveAsync();
        Assert.Equal(1, Count(vehicle));

        var crew = Assert.Single(vehicle.Abilities.OfType<ActivatedAbility>());
        game.Script(game.Alice).QueueChoice(_ => [source]);
        Assert.True(await game.ActivateAsync(game.Alice, crew));
        await game.ResolveAsync();
        Assert.True(vehicle.IsEffectivelyCreature());

        var declarations = game.Record<Majik.Core.Domain.DomainEvents.CreatureAttacksEvent>();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(vehicle, game.Bob)]));
        await game.RunTurnAsync(game.Alice);
        Assert.Same(vehicle, Assert.Single(declarations).Attacker);
        Assert.Equal(2, Count(vehicle));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TwoControllerIndependentCopiesKeepTheObjectAfterTheirSourceLeaves(int seats)
    {
        using var game = CommanderTable(seats, ["Forest"]);
        var source = game.Place(game.Alice, Janice);
        var commander = (Permanent)game.CommandersOf(game.Alice).Single();
        Enter(game, commander, game.Alice);
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        var entry = Assert.IsType<StackEntry>(Assert.Single(game.Services.Stack.TargetableEntries()));
        var original = Assert.IsType<TriggeredAbility>(entry.Object);
        var copied = OntoTheStack.CopyTriggeredMode(game.Services.Stack, entry, game.Bob, game.Services.EventBus);
        Assert.Equal(original.TriggeringObject, copied.TriggeringObject);
        Assert.Same(game.Bob, copied.Controller);
        game.Leave(source, ZoneType.Exile);

        await game.ResolveAsync();
        Assert.Equal(2, Count(commander));
        Assert.Contains(game.Alice.Zones.Battlefield.CardsView, land => land.Name == "Forest");
        Assert.Contains(game.Bob.Zones.Battlefield.CardsView, land => land.Name == "Swamp");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AReturnedCommanderCannotReceiveTheCounterAndTheLandStillEnters(int seats)
    {
        using var game = CommanderTable(seats, ["Forest"]);
        game.Place(game.Alice, Janice);
        game.Place(game.Alice, "Kazandu Nectarpot");
        var controller = game.Alice;
        var commander = (Permanent)game.CommandersOf(controller).Single();
        Enter(game, commander, controller);
        game.Services.Triggers.PutPendingTriggersOnStack(controller);
        var previous = commander.Ref;
        game.Leave(commander, ZoneType.Exile);
        game.Services.Zones.MoveCard(commander, ZoneType.Exile, ZoneType.Battlefield, game.Bob);
        Assert.NotEqual(previous, commander.Ref);
        var before = controller.LifeTotal;

        await game.ResolveAsync();
        Assert.Equal(0, Count(commander));
        Assert.Equal(before + 1, controller.LifeTotal);
        Assert.True(Assert.IsAssignableFrom<Permanent>(Assert.Single(controller.Zones.Battlefield.CardsView,
            card => card.Name == "Forest")).IsTapped);
        Assert.Equal(0, game.Services.LandDrops.DropsUsedThisTurn(controller));
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(4, 0)]
    [InlineData(2, 1)]
    [InlineData(4, 1)]
    [InlineData(2, 100)]
    [InlineData(4, 100)]
    public async Task ACompleteMissRevealsEveryCardAndKeepsThemAllInTheLibrary(int seats, int size)
    {
        var names = Enumerable.Range(0, size).Select(i => i % 2 == 0 ? "Hill Giant" : "Grizzly Bears").ToArray();
        using var game = CommanderTable(seats, names);
        game.Place(game.Alice, Janice);
        var original = game.Alice.Zones.Library.CardsView.ToArray();
        var events = game.Record<CardRevealedEvent>();
        var commander = (Permanent)game.CommandersOf(game.Alice).Single();

        Enter(game, commander, game.Alice);
        await game.ResolveAsync();

        Assert.Equal(1, Count(commander));
        Assert.Equal(original, events.Select(reveal => reveal.Card));
        var remainder = game.Alice.Zones.Library.CardsView.ToArray();
        Assert.Equal(original.Select(card => card.InstanceId).Order(), remainder.Select(card => card.InstanceId).Order());
        if (size == 100) Assert.False(original.SequenceEqual(remainder));
    }

    [Fact]
    public async Task TheForkRetainsTheWaitingObjectEvenWhenItsSourceIsRemovedInTheFork()
    {
        using var game = CommanderTable(4, ["Grizzly Bears", "Forest", "Island"]);
        var source = game.Place(game.Alice, Janice);
        var commander = (Permanent)game.CommandersOf(game.Alice).Single();
        Enter(game, commander, game.Alice);
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        var parent = StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
        var fork = SandboxGame.From(game.Players, new GameRandom(373), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        using (fork.Driver.Open())
        {
            Assert.Empty(fork.State.StackCopyIssues);
            var copy = (Permanent)fork.State.CardMap[commander.InstanceId];
            fork.Game.Services.Zones.MoveCardTo(fork.State.CardMap[source.InstanceId], ZoneType.Exile);
            await fork.Driver.PriorityRoundAsync();

            Assert.Equal(1, Count(copy));
            Assert.Contains(fork.State.PlayerFor(game.Alice).Zones.Battlefield.CardsView, land => land.Name == "Forest");
        }
        Assert.Equal(parent, StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount));
        await game.ResolveAsync();
        Assert.Equal(1, Count(commander));
    }

    [Fact]
    public async Task ADepartingControllerLosesTheWaitingAbility()
    {
        using var game = CommanderTable(4, ["Forest"]);
        game.Place(game.Alice, Janice);
        var commander = (Permanent)game.CommandersOf(game.Alice).Single();
        Enter(game, commander, game.Alice);
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        Assert.Equal(1, game.Services.Stack.Count);

        game.Game.Leave(game.Alice, LeaveReason.Conceded);
        await game.ResolveAsync();
        Assert.True(game.Alice.HasLost);
        Assert.Equal(0, game.Services.Stack.Count);
        Assert.Equal(0, Count(commander));
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(2, 1)]
    [InlineData(4, 0)]
    [InlineData(4, 1)]
    public async Task TheProductInstallsOneProvedAbilityForBothEvents(int seats, int half)
    {
        var when = new WatchedEntersOrAttacksEventGame();
        var then = new CounterThenRevealFirstLandInstructionGame();
        var head = WatchedEntersOrAttacksEventGame.Head;
        var words = CounterThenRevealFirstLandInstructionGame.Example;
        Assert.True(TriggerProductGame.Allowed(head, words));
        Assert.False(TriggerProductGame.Allowed("Whenever this creature enters or attacks", words));
        Assert.False(TriggerProductGame.Allowed(head, words.Replace("battlefield tapped", "battlefield", StringComparison.Ordinal)));
        using var game = new TestGame(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library),
            carol: seats == 4 ? new(Deck: ScenarioKit.Library) : null, dave: seats == 4 ? new(Deck: ScenarioKit.Library) : null);
        await TriggerProductGame.Play(game, game.Bob, game.Alice, when, head, then, words, half: half);
    }

    [Fact]
    public async Task AWaitingForkAndItsParentCanOrderTheTwoCommandersDifferently()
    {
        using var game = CommanderTable(4, ["Forest", "Island"]);
        game.Place(game.Alice, Janice);
        var first = (Permanent)game.CommandersOf(game.Alice).Single();
        var last = (Permanent)game.CommandersOf(game.Bob).Single();
        using (game.Services.Zones.Simultaneously())
        {
            Enter(game, first, game.Alice);
            Enter(game, last, game.Alice);
        }

        var childAgent = new ScriptedAgent { PlainAnswers = true };
        childAgent.QueueTriggerOrder(order => order.Reverse().ToArray());
        game.Script(game.Alice).QueueTriggerOrder(order => order);
        var fork = SandboxGame.From(game.Players, new GameRandom(207),
            player => player.Id == game.Alice.Id ? childAgent : new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        var parentCounters = game.Record<CounterAddedEvent>();

        var childOrder = new List<Guid>();
        using (fork.Driver.Open())
        {
            Assert.Empty(fork.State.StackCopyIssues);
            fork.Game.Services.EventBus.Subscribe<CounterAddedEvent>(counter => childOrder.Add(counter.Target.InstanceId));
            await fork.Driver.PriorityRoundAsync();
        }
        Assert.Empty(parentCounters);
        Assert.Equal(2, game.Services.Triggers.PendingCount);
        await game.ResolveAsync();

        Assert.Equal(2, childOrder.Count);
        Assert.Equal(parentCounters.Select(counter => counter.Target.InstanceId).Reverse(), childOrder);
        Assert.Contains(first.InstanceId, childOrder);
        Assert.Contains(last.InstanceId, childOrder);
    }

    [Theory]
    [InlineData(2, 0)]
    [InlineData(2, 1)]
    [InlineData(4, 0)]
    [InlineData(4, 1)]
    public async Task TheChosenCounterReplacementOrderFinishesBeforeTheReveal(int seats, int first)
    {
        using var game = CommanderTable(seats, ["Forest"]);
        game.Place(game.Alice, Janice);
        await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
        var commander = (Permanent)game.CommandersOf(game.Alice).Single();
        game.Services.Replacements.Register(new LambdaReplacement<CounterAddIntent>(
            (intent, _) => ReferenceEquals(intent.Target, commander),
            (intent, _) => intent with { Amount = intent.Amount + 1 }, oneShot: true, tag: "One extra counter"));
        game.Script(game.Alice).QueueReplacementOrder(first);
        var atReveal = new List<int>();
        game.Services.EventBus.Subscribe<CardRevealedEvent>(_ => atReveal.Add(Count(commander)));
        Enter(game, commander, game.Alice);
        await game.ResolveAsync();

        var offered = Assert.Single(game.Script(game.Alice).ReplacementOrdersAsked);
        Assert.Equal(2, offered.Count);
        var expected = offered[first].StartsWith("Doubling Season", StringComparison.Ordinal) ? 3 : 4;
        Assert.Equal(expected, Count(commander));
        Assert.Equal(expected, Assert.Single(atReveal));
    }

    private static TestGame CommanderTable(int seats, string[] library, string leader = Isamaru)
    {
        var alice = new TestSeat(Deck: library, Commanders: [leader]);
        var other = new TestSeat(Deck: ["Swamp", "Swamp"], Commanders: [Yargle]);
        return new TestGame(alice, other, seats == 4 ? other : null, format: GameFormat.Commander,
            dave: seats == 4 ? other : null);
    }

    private static void Enter(TestGame game, Permanent commander, Player you) =>
        game.Services.Zones.MoveCard(commander, ZoneType.Command, ZoneType.Battlefield, you);

    private static int Count(Permanent permanent) => permanent.Counters.Count(CounterType.PlusOnePlusOne);
}
