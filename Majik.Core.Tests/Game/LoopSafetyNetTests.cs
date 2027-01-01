using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;

using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Game;

/// <summary>
/// LoopSafetyNet: a hard cap, not CR 733. A step that never ends (a runaway
/// activate-resolve loop, or a stack that only grows) ends the game as a draw
/// (CR 104.4b) and is published as a LoopSafetyNetTrippedEvent. An ordinary
/// step does not trip it.
/// </summary>
public class LoopSafetyNetTests
{
    private readonly TestGame _game = new();
    private IEventBus _bus => _game.Services.EventBus;
    private Majik.Core.Stack.Stack _stack => _game.Services.Stack;
    private Player _alice => _game.Alice;
    private Player _bob => _game.Bob;
    private readonly Creature _source;
    private int _resolved;

    public LoopSafetyNetTests()
    {
        _source = _game.Place(_alice, new Creature("Looper", "1G", 2, 2));
    }

    // Each activation puts a fresh ability on the stack.
    private Task<bool> PushAbility(Player p, PriorityAction.ActivateAbility a, GameContext ctx)
    {
        _stack.Push(new TriggeredAbility(_source, _alice, Triggers.OnEnterBattlefieldSelf(_source),
            effects: new IEffect[] { new Effect("tick", () => _resolved++) }));
        return Task.FromResult(true);
    }

    private static PriorityAction.ActivateAbility Activate() => new(null!, Array.Empty<object>());

    private PriorityLoop NewLoop(IPlayerAgent alice, IPlayerAgent bob,
        Func<Player, GameContext, CancellationToken, Task<bool>>? asyncTriggerDrain = null) => new(
        players: new[] { _alice, _bob },
        priority: _game.Services.Priority,
        stack: _stack,
        stackResolver: _game.Services.Resolver,
        zoneService: _game.Services.Zones,
        agents: new Dictionary<Player, IPlayerAgent> { [_alice] = alice, [_bob] = bob },
        turnNumberAccessor: () => 7,
        phaseAccessor: () => StepStateType.PreCombatMain,
        landDropTracker: new LandDropTracker(),
        activateDispatcher: PushAbility,
        asyncTriggerDrain: asyncTriggerDrain,
        eventBus: _bus);

    [Fact]
    public async Task ARunawayActivateResolveLoop_EndsTheGameAsADraw_AndIsReported()
    {
        // Alice activates, then passes; Bob passes; the ability resolves; again.
        // The per-round 500-action cap never fires: each resolution starts a
        // new round.
        var alice = new ScriptedAgent();
        var bob = new ScriptedAgent();
        for (var i = 0; i < 200; i++)
        {
            alice.QueuePriority(Activate());
            alice.QueuePriority(PriorityAction.Pass);
            bob.QueuePriority(PriorityAction.Pass);
        }
        var tripped = new List<LoopSafetyNetTrippedEvent>();
        _bus.Subscribe<LoopSafetyNetTrippedEvent>(tripped.Add);
        using var _ = LoopSafetyNet.OverrideForTest(actionLimit: 40, stackDepthLimit: null);

        await NewLoop(alice, bob).RunUntilRoundEndsAsync(_alice);

        _resolved.Should().BeLessThan(40, "the net stopped the loop");
        (_alice.HasLost, _bob.HasLost).Should().Be((true, true), "a draw: everyone still in the game loses at once (CR 104.4a)");
        var e = tripped.Should().ContainSingle().Subject;
        e.Message.Should().Contain("CR 104.4b").And.Contain("safety net").And.Contain("turn 7");
        e.ActionsThisStep.Should().Be(41);
    }

    [Fact]
    public async Task AStackThatOnlyGrows_EndsTheGameAsADraw_AndIsReported()
    {
        var alice = new ScriptedAgent();
        for (var i = 0; i < 50; i++) alice.QueuePriority(Activate());
        var tripped = new List<LoopSafetyNetTrippedEvent>();
        _bus.Subscribe<LoopSafetyNetTrippedEvent>(tripped.Add);
        using var _ = LoopSafetyNet.OverrideForTest(actionLimit: null, stackDepthLimit: 5);

        await NewLoop(alice, new ScriptedAgent()).RunUntilRoundEndsAsync(_alice);

        (_alice.HasLost, _bob.HasLost).Should().Be((true, true));
        tripped.Should().ContainSingle().Which.StackDepth.Should().Be(6);
        _resolved.Should().Be(0, "nothing resolves into a game that has ended");
    }

    [Fact]
    public async Task ALargeInitialTriggerBatchGetsPriorityAndResolves()
    {
        var tripped = new List<LoopSafetyNetTrippedEvent>();
        _bus.Subscribe<LoopSafetyNetTrippedEvent>(tripped.Add);
        using var net = LoopSafetyNet.OverrideForTest(actionLimit: null, stackDepthLimit: 5);
        var drained = false;

        await NewLoop(new ScriptedAgent { PlainAnswers = true }, new ScriptedAgent { PlainAnswers = true }, Drain)
            .RunUntilRoundEndsAsync(_alice);

        _resolved.Should().Be(6);
        tripped.Should().BeEmpty();
        (_alice.HasLost, _bob.HasLost).Should().Be((false, false));

        async Task<bool> Drain(Player player, GameContext context, CancellationToken ct)
        {
            if (drained) return false;
            drained = true;
            for (var i = 0; i < 6; i++) await PushAbility(player, Activate(), context);
            return true;
        }
    }

    [Fact]
    public async Task TriggersThatKeepFeedingTheDrainAreStillStopped()
    {
        var tripped = new List<LoopSafetyNetTrippedEvent>();
        _bus.Subscribe<LoopSafetyNetTrippedEvent>(tripped.Add);
        using var net = LoopSafetyNet.OverrideForTest(actionLimit: null, stackDepthLimit: 5);

        await NewLoop(new ScriptedAgent(), new ScriptedAgent(),
            (player, context, _) => PushAbility(player, Activate(), context)).RunUntilRoundEndsAsync(_alice);

        _resolved.Should().Be(0);
        tripped.Should().ContainSingle().Which.StackDepth.Should().Be(6);
    }

    // The stack grows by one object a round, so only the whole step shows the loop.
    [Fact]
    public async Task ALoopThatAddsTwoTriggersForEachOneThatResolvesIsStoppedByItsGrowth()
    {
        var tripped = new List<LoopSafetyNetTrippedEvent>();
        _bus.Subscribe<LoopSafetyNetTrippedEvent>(tripped.Add);
        using var net = LoopSafetyNet.OverrideForTest(actionLimit: 100, stackDepthLimit: 5);
        PushTwoWhenItResolves();

        await NewLoop(new ScriptedAgent { PlainAnswers = true }, new ScriptedAgent { PlainAnswers = true })
            .RunUntilRoundEndsAsync(_alice);

        _resolved.Should().Be(5);
        tripped.Should().ContainSingle().Which.StackDepth.Should().Be(6);

        void PushTwoWhenItResolves() => _stack.Push(new TriggeredAbility(_source, _alice,
            Triggers.OnEnterBattlefieldSelf(_source), effects: [new Effect("two more", () =>
            {
                _resolved++;
                PushTwoWhenItResolves();
                PushTwoWhenItResolves();
            })]));
    }

    [Fact]
    public async Task AStackThatNoStepCanResolveEndsTheGameAtOnce()
    {
        var tripped = new List<LoopSafetyNetTrippedEvent>();
        _bus.Subscribe<LoopSafetyNetTrippedEvent>(tripped.Add);
        using var net = LoopSafetyNet.OverrideForTest(actionLimit: 20, stackDepthLimit: null);
        for (var i = 0; i < 21; i++) await PushAbility(_alice, Activate(), null!);

        await NewLoop(new ScriptedAgent { PlainAnswers = true }, new ScriptedAgent { PlainAnswers = true })
            .RunUntilRoundEndsAsync(_alice);

        _resolved.Should().Be(0);
        tripped.Should().ContainSingle().Which.StackDepth.Should().Be(21);
    }

    // CR 603.3b. More triggers than the limit, put on the stack together, are no loop.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ABatchOfAThousandTriggersResolvesAtEveryTableSize(int seats)
    {
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());
        var warden = game.Place(game.Alice, new Creature("Warden", "W", 1, 1));
        var tripped = game.Record<LoopSafetyNetTrippedEvent>();
        for (var i = 0; i < 1_024; i++)
            game.Services.Stack.Push(new TriggeredAbility(warden, game.Alice, Triggers.OnEnterBattlefieldSelf(warden),
                effects: [new Effect("tick", () => _resolved++)]));

        await game.ResolveAsync();

        _resolved.Should().Be(1_024);
        tripped.Should().BeEmpty();
        game.Players.Should().HaveCount(seats).And.OnlyContain(p => !p.HasLost);
    }

    [Fact]
    public async Task AnOrdinaryStep_DoesNotTripTheNet()
    {
        // Three activations, each resolved, then both pass on an empty stack.
        var alice = new ScriptedAgent();
        var bob = new ScriptedAgent();
        for (var i = 0; i < 3; i++)
        {
            alice.QueuePriority(Activate());
            alice.QueuePriority(PriorityAction.Pass);
            bob.QueuePriority(PriorityAction.Pass);
        }
        alice.QueuePriority(PriorityAction.Pass);
        bob.QueuePriority(PriorityAction.Pass);
        var tripped = new List<LoopSafetyNetTrippedEvent>();
        _bus.Subscribe<LoopSafetyNetTrippedEvent>(tripped.Add);

        await NewLoop(alice, bob).RunUntilRoundEndsAsync(_alice);

        _resolved.Should().Be(3);
        tripped.Should().BeEmpty();
        (_alice.HasLost, _bob.HasLost).Should().Be((false, false));
    }

    [Fact]
    public void TheCaps_AreAtLeastTwentyTimesTheGatesMeasuredMaxima()
    {
        // Measured over the full-game gate (1250 games, 3 runs): at most 26
        // actions + resolutions in one step, and a stack 12 deep.
        LoopSafetyNet.MaxActionsPerStep.Should().BeGreaterThanOrEqualTo(26 * 20);
        LoopSafetyNet.MaxStackDepth.Should().BeGreaterThanOrEqualTo(12 * 20);
    }

    [Fact]
    public async Task ATrippedNet_PublishesALossForEachPlayer_AndWritesNothingToStderr()
    {
        // CR 104.4a — a draw: every player still in the game loses at once, so
        // each gets the same PlayerLostEvent any other loss publishes (the
        // facade's game-over gates and the wire both read it).
        var alice = new ScriptedAgent();
        for (var i = 0; i < 50; i++) alice.QueuePriority(Activate());
        var lost = new List<Player>();
        _bus.Subscribe<PlayerLostEvent>(e => lost.Add(e.Player));
        using var _ = LoopSafetyNet.OverrideForTest(actionLimit: null, stackDepthLimit: 5);
        var stderr = System.Console.Error;
        var captured = new System.IO.StringWriter();
        System.Console.SetError(captured);
        try
        {
            await NewLoop(alice, new ScriptedAgent()).RunUntilRoundEndsAsync(_alice);
        }
        finally
        {
            System.Console.SetError(stderr);
        }

        lost.Should().BeEquivalentTo(new[] { _alice, _bob });
        captured.ToString().Should().NotContain("safety net", "the LoopSafetyNetTrippedEvent is the report");
    }
}