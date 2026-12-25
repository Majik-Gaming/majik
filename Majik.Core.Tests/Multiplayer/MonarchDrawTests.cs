using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Multiplayer;

/// <summary>CR 726.2. The end-step draw in a running game.</summary>
public sealed class MonarchDrawTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnlyTheHoldersEndStepQueuesADrawAndTheOriginalHolderDraws(bool transferWhilePending)
    {
        using var table = DrawGame();
        var draws = table.Record<CardDrawnEvent>();
        var firings = table.Record<TriggeredAbilityTriggeredEvent>();
        await table.BeginStepAsync(StepStateType.End); // No monarch yet.
        table.Game.BecomeMonarch(table.Bob);
        await table.BeginStepAsync(StepStateType.End); // Alice's end step.
        table.SetTurn(table.Bob);
        await table.BeginStepAsync(StepStateType.Upkeep);
        Assert.Empty(firings);
        Assert.Empty(draws);

        var pendingCount = 0;
        table.Services.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(_ =>
        {
            pendingCount = table.Services.Triggers.PendingCount;
            if (transferWhilePending) table.Game.BecomeMonarch(table.Carol);
        });
        table.Script(table.Bob).QueuePriorityAt(StepStateType.End, ctx =>
        {
            var trigger = Assert.IsType<TriggeredAbility>(Assert.Single(ctx.Stack.GetAll()));
            Assert.Same(table.Bob, trigger.Controller);
            Assert.Same(table.Bob, trigger.TriggeringPlayer);
            Assert.IsType<string>(trigger.Source);
            Assert.Null(trigger.SourceObject);
            Assert.Empty(trigger.TargetRequests);
            Assert.Empty(draws);
            if (!transferWhilePending) table.Game.BecomeMonarch(table.Carol);
            return PriorityAction.Pass;
        });

        await table.BeginStepAsync(StepStateType.End);

        Assert.Equal(1, pendingCount);
        Assert.Single(firings);
        Assert.Same(table.Carol, table.Game.Monarch);
        Assert.Same(table.Bob, Assert.Single(draws).Player);
    }

    [Fact]
    public async Task AcquiringDuringEndStepPriorityDoesNotFireThatStep()
    {
        using var table = DrawGame();
        var firings = table.Record<TriggeredAbilityTriggeredEvent>();
        table.SetTurn(table.Bob);
        table.Script(table.Bob).QueuePriorityAt(StepStateType.End, _ =>
        {
            table.Game.BecomeMonarch(table.Bob);
            return PriorityAction.Pass;
        });

        await table.BeginStepAsync(StepStateType.End);
        Assert.Same(table.Bob, table.Game.Monarch);
        Assert.Empty(firings);
        Assert.Empty(table.Bob.Zones.Hand.GetCards());

        table.SetTurn(table.Bob, turn: 2);
        await table.BeginStepAsync(StepStateType.End);
        Assert.Single(firings);
        Assert.Single(table.Bob.Zones.Hand.GetCards());
    }

    [Fact]
    public async Task ACounterSpellForTriggeredAbilitiesCanStopTheDraw()
    {
        using var table = DrawGame();
        table.Game.BecomeMonarch(table.Bob);
        table.SetTurn(table.Bob);
        var counter = table.Place(table.Alice, "Tale's End", ZoneType.Hand);
        var firings = table.Record<TriggeredAbilityTriggeredEvent>();
        var draws = table.Record<CardDrawnEvent>();
        table.Script(table.Alice).QueuePriorityAt(StepStateType.End, ctx =>
        {
            table.AddMana(table.Alice, "1U");
            table.Script(table.Alice).QueueTargets([Assert.Single(ctx.Stack.TargetableEntries())]);
            return new PriorityAction.CastSpell(counter, []);
        });

        await table.BeginStepAsync(StepStateType.End);

        Assert.Single(firings);
        Assert.Contains(counter, table.Alice.Zones.Graveyard.GetCards());
        Assert.Empty(draws);
        Assert.Empty(table.Services.Stack.GetAll());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASeparateDrawAbilityOrdersAndResolvesIndependently(bool differentController)
    {
        using var table = DrawGame();
        table.Game.BecomeMonarch(table.Bob);
        table.SetTurn(table.Bob);
        var controller = differentController ? table.Carol : table.Bob;
        var source = (Permanent)table.Place(controller, "Grizzly Bears");
        var beginsMonarchEndStep = new EventTriggerCondition<StepStartedEvent>((step, ability) =>
        {
            if (step.StepType != StepStateType.End || step.Player != table.Game.Monarch) return false;
            ((TriggeredAbility)ability!).SetTriggeringPlayer(step.Player);
            return true;
        });
        var extra = new TriggeredAbility(source, controller, beginsMonarchEndStep,
            effects: [new ExtraDraw()]);
        table.Services.Triggers.RegisterTriggeredAbility(extra);
        var draws = table.Record<CardDrawnEvent>();
        var agent = new DrawAgent
        {
            OrderTriggers = triggers =>
            {
                var inherent = Assert.Single(triggers, trigger => trigger.Source is string);
                Assert.Same(extra, Assert.Single(triggers, trigger => trigger.Source == source));
                return [inherent, extra]; // Bottom to top.
            },
            Priority = ctx =>
            {
                if (ctx.Stack.GetAll().Count == 1)
                {
                    Assert.Same(table.Bob, Assert.Single(draws).Player);
                    Assert.IsType<string>(Assert.IsAssignableFrom<ITriggeredAbility>(ctx.Stack.GetAll()[0]).Source);
                }
                return PriorityAction.Pass;
            },
        };
        table.SetAgent(table.Bob, agent);

        await table.BeginStepAsync(StepStateType.End);

        Assert.Equal(differentController ? 0 : 1, agent.TriggerOrders);
        Assert.Equal(2, draws.Count);
        Assert.All(draws, draw => Assert.Same(table.Bob, draw.Player));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ADepartingControllerLosesTheDraw(bool onStack)
    {
        using var table = DrawGame();
        table.Game.BecomeMonarch(table.Bob);
        table.SetTurn(table.Bob);
        var firings = table.Record<TriggeredAbilityTriggeredEvent>();
        var draws = table.Record<CardDrawnEvent>();
        var stackCountAtConcession = -1;
        Task? concession = null;
        if (onStack)
        {
            table.Script(table.Alice).QueuePriorityAt(StepStateType.End, ctx =>
            {
                stackCountAtConcession = ctx.Stack.GetAll().Count;
                concession = table.Game.ConcedeWhenNextChecked(table.Bob);
                return PriorityAction.Pass;
            });
        }
        else
        {
            table.Services.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(_ =>
                concession = table.Game.ConcedeWhenNextChecked(table.Bob));
        }

        await table.BeginStepAsync(StepStateType.End);

        Assert.Single(firings);
        Assert.True(concession?.IsCompletedSuccessfully);
        if (onStack) Assert.Equal(1, stackCountAtConcession);
        Assert.True(table.Bob.HasLost);
        Assert.Same(table.Carol, table.Game.Monarch);
        Assert.Empty(draws);
        Assert.Equal(0, table.Services.Triggers.PendingCount);
        Assert.Empty(table.Services.Stack.GetAll());
    }

    [Fact]
    public async Task DrawWaitsForReplacementOrderAndConsumesTheOneShotOnlyOnce()
    {
        using var table = DrawGame();
        table.Game.BecomeMonarch(table.Bob);
        table.SetTurn(table.Bob);
        var draws = table.Record<CardDrawnEvent>();
        var ask = new TaskCompletionSource<IReadOnlyList<string>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var answer = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var agent = new DrawAgent
        {
            OrderReplacements = (orders, ct) =>
            {
                ask.SetResult(orders);
                return answer.Task.WaitAsync(ct);
            },
        };
        agent.OptionalAnswers.Enqueue(false);
        agent.OptionalAnswers.Enqueue(true);
        agent.OptionalAnswers.Enqueue(false);
        table.SetAgent(table.Bob, agent);

        var oneShotUses = 0;
        var optional = new LambdaReplacement<DrawCardIntent>(
            (intent, _) => intent.Player == table.Bob, (intent, _) => intent,
            async (intent, _, ctx) => await ctx.Decisions.Ask(new YesNo(intent.Player,
                new DecisionContext(DecisionReason.May, "Skip this draw?") { View = ctx.Game }), ctx.Ct)
                ? null : intent,
            tag: "Optional draw skip");
        var oneShot = new LambdaReplacement<DrawCardIntent>(
            (intent, _) => intent.Player == table.Bob, (_, _) => null,
            (_, _, _) =>
            {
                oneShotUses++;
                return new ValueTask<DrawCardIntent?>((DrawCardIntent?)null);
            }, oneShot: true, tag: "Skip one draw");
        table.Services.Replacements.Register(optional);
        table.Services.Replacements.Register(oneShot);

        var step = table.BeginStepAsync(StepStateType.End);
        try
        {
            Assert.Same(ask.Task, await Task.WhenAny(step, ask.Task));
            var choices = await ask.Task;
            Assert.Equal(2, choices.Count);
            Assert.False(step.IsCompleted);
            Assert.Empty(draws);
            Assert.Equal(0, oneShotUses);
            var first = Assert.Single(choices, label => label.StartsWith("Optional draw skip", StringComparison.Ordinal));
            answer.SetResult(Array.IndexOf(choices.ToArray(), first));
        }
        finally
        {
            answer.TrySetResult(0);
            await step;
        }

        Assert.Empty(draws);
        Assert.Equal(1, oneShotUses);
        table.SetTurn(table.Bob, turn: 2);
        await table.BeginStepAsync(StepStateType.End);
        Assert.Empty(draws); // Accepted the optional replacement.
        table.SetTurn(table.Bob, turn: 3);
        await table.BeginStepAsync(StepStateType.End);

        Assert.Same(table.Bob, Assert.Single(draws).Player);
        Assert.Equal(1, oneShotUses);
        Assert.Empty(agent.OptionalAnswers);
    }

    [Fact]
    public async Task DrawingFromAnEmptyLibraryLosesAtTheNextCheckAndPassesTheTitle()
    {
        using var table = new TestGame(carol: new());
        table.Game.BecomeMonarch(table.Bob);
        table.SetTurn(table.Bob);
        var draws = table.Record<CardDrawnEvent>();
        var losses = table.Record<PlayerLostEvent>();
        var changes = table.Record<MonarchChangedEvent>();

        await table.BeginStepAsync(StepStateType.End);

        Assert.Empty(draws);
        Assert.Same(table.Bob, Assert.Single(losses).Player);
        Assert.Same(table.Carol, table.Game.Monarch);
        Assert.Same(table.Carol, Assert.Single(changes).NewMonarch);
        Assert.Empty(table.Services.Stack.GetAll());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ACopyResolvesItsOwnDrawAndRestoresTheFutureListeners(bool onStack, bool explicitStack)
    {
        using var table = DrawGame();
        table.Game.BecomeMonarch(table.Bob);
        table.SetTurn(table.Bob);
        var liveDraws = table.Record<CardDrawnEvent>();
        SandboxGame? fork = null;
        string? forkBefore = null;
        async Task ResolveInFork(SandboxGame copy)
        {
            var copiedBob = copy.State.PlayerFor(table.Bob);
            var copiedCarol = copy.State.PlayerFor(table.Carol);
            using var scope = copy.Driver.Open();
            copy.Driver.SetPosition(copiedBob, 1, StepStateType.End);
            Assert.Same(copiedBob, copy.Game.Monarch);
            Assert.Equal(2, copy.Game.Services.Triggers.RegisteredCount);
            Assert.Equal(onStack ? 0 : 1, copy.Game.Services.Triggers.PendingCount);
            Assert.Equal(onStack ? 1 : 0, copy.Game.Services.Stack.GetAll().Count);
            Assert.Equal(forkBefore, StateFingerprint.Of(copy.Game.Players, copy.Game.Services.Stack,
                copy.Game.Services.Triggers.PendingCount));

            copy.Game.BecomeMonarch(copiedCarol);
            await copy.Driver.PriorityRoundAsync();
            Assert.Single(copiedBob.Zones.Hand.GetCards());
            Assert.Empty(copiedCarol.Zones.Hand.GetCards());
            copy.Game.BecomeMonarch(copiedBob);
            copy.Driver.SetPosition(copiedBob, 2, StepStateType.PreCombatMain);
            copy.Driver.BeginStep(StepStateType.End);
            await copy.Driver.PriorityRoundAsync();
            Assert.Equal(2, copiedBob.Zones.Hand.GetCards().Count());
        }

        void Capture()
        {
            forkBefore = StateFingerprint.Of(table.Players, table.Services.Stack, table.Services.Triggers.PendingCount);
            fork = SandboxGame.From(table.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
                liveStack: explicitStack ? table.Services.Stack : null);
            table.Game.ConcedeWhenNextChecked(table.Bob);
        }

        if (onStack)
        {
            table.Script(table.Alice).QueuePriorityAt(StepStateType.End, _ =>
            {
                Capture();
                return PriorityAction.Pass;
            });
        }
        else
        {
            table.Services.EventBus.Subscribe<TriggeredAbilityTriggeredEvent>(_ => Capture());
        }
        await table.BeginStepAsync(StepStateType.End);

        Assert.NotNull(fork);
        await ResolveInFork(fork);
        Assert.Empty(liveDraws);
        Assert.Same(table.Carol, table.Game.Monarch);
        Assert.Empty(table.Services.Stack.GetAll());
        Assert.Equal(0, table.Services.Triggers.PendingCount);
    }

    private static TestGame DrawGame() => new(bob: new(Deck: ["Mountain", "Island", "Plains"]), carol: new());

    private sealed class ExtraDraw : IEffect
    {
        public string Description => "Draw a card";

        public async ValueTask ExecuteAsync(ResolutionContext ctx) =>
            await Fx.DrawCardsAsync(ctx.TriggeringPlayer!, 1, ctx);
    }

    private sealed class DrawAgent : StubAgent, IPlayerAgent
    {
        public Func<IReadOnlyList<ITriggeredAbility>, IReadOnlyList<ITriggeredAbility>>? OrderTriggers { get; init; }
        public Func<IReadOnlyList<string>, CancellationToken, Task<int>>? OrderReplacements { get; init; }
        public Func<GameContext, PriorityAction>? Priority { get; init; }
        public Queue<bool> OptionalAnswers { get; } = new();
        public int TriggerOrders { get; private set; }

        public Task<PriorityAction> ChoosePriorityActionAsync(GameContext ctx, CancellationToken ct = default) =>
            Task.FromResult(Priority?.Invoke(ctx) ?? PriorityAction.Pass);

        public Task<IReadOnlyList<ITriggeredAbility>> OrderTriggersAsync(GameContext ctx,
            IReadOnlyList<ITriggeredAbility> mine, CancellationToken ct = default)
        {
            TriggerOrders++;
            return Task.FromResult(OrderTriggers!(mine));
        }

        public Task<int> ChooseReplacementOrderAsync(GameContext ctx, IReadOnlyList<string> orders,
            CancellationToken ct = default) => OrderReplacements!(orders, ct);

        public Task<bool> ChooseOptionalAsync(string question, BotIntent intent, string? sourceCardName,
            CancellationToken ct = default) => Task.FromResult(OptionalAnswers.Dequeue());
    }
}
