using System.Reflection;
using FluentAssertions;
using Microsoft.Extensions.Time.Testing;
using Majik.Core.Api;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Tokens;
using Majik.Core.Events;
using Xunit;
using Majik.TestSupport;

namespace Majik.Bot.Tests.FullGameGate;

/// <summary>
/// The gate's own plumbing, run in the ordinary test loop (not the
/// FullGameGate category): a throwing event handler in a gate game is a
/// failure signature, and the gate restores the process-wide handler-error
/// hook when it is done.
/// </summary>
[Collection(HandlerHookCollection.Name)]
public class FullGameGateRunnerTests
{
    [Theory, InlineData(true), InlineData(false)]
    public async Task ACopyCountsForItsCastOnlyWhenItChangedTheGame(bool hasLibraryCard)
    {
        using var game = new TestGame(alice: new TestSeat(Deck: hasLibraryCard ? ["Mountain"] : []));
        var player = game.Alice;
        var ascension = (Permanent)game.Place(player, "Pyromancer Ascension");
        ascension.Counters.Add(CounterType.Quest, 2);
        var card = game.Place(player, "Wrenn's Resolve", ZoneType.Hand);
        game.AddMana(player, "{1}{R}");
        game.Script(player).QueueYesNo(true);
        var copies = game.Record<SpellCopiedEvent>();
        var noChange = new NoChangeDetector(game.Game);

        Assert.True(await game.CastAsync(player, card));
        await game.ResolveAsync();

        var copy = Assert.Single(copies);
        Assert.Same(card, copy.Original?.Card);
        Assert.Equal(hasLibraryCard, player.Zones.Exile.CardsView.Any(card => card.Name == "Mountain"));
        Assert.Equal(hasLibraryCard ? 0 : 1, noChange.Counts.GetValueOrDefault("NoChange|Cast|Wrenn's Resolve"));
    }

    /// <summary>CR 120.3, 208.1. Damage on an animated land is a change of the game; damage it already carries
    /// hides no spell that does nothing.</summary>
    [Fact]
    public async Task DamageOnAnAnimatedLandCounts_AndHidesNoSpellThatDoesNothing()
    {
        using var game = new TestGame(alice: new TestSeat(Deck: []));
        var village = (Permanent)game.Place(game.Bob, "Treetop Village");
        Majik.Core.Effects.TypeEffects.RegisterLandAnimation(game.Services.Effects, village, null, 3, 3, grantsHaste: false);
        var noChange = new NoChangeDetector(game.Game);

        game.AddMana(game.Alice, "{R}");
        Assert.True(await game.CastAsync(game.Alice, game.Place(game.Alice, "Shock", ZoneType.Hand), village));
        await game.ResolveAsync();
        Assert.Equal(2, village.MarkedDamage);
        Assert.Empty(noChange.Counts);

        game.AddMana(game.Alice, "{1}{R}");
        Assert.True(await game.CastAsync(game.Alice, game.Place(game.Alice, "Wrenn's Resolve", ZoneType.Hand)));
        await game.ResolveAsync();
        Assert.Equal(1, noChange.Counts.GetValueOrDefault("NoChange|Cast|Wrenn's Resolve"));
    }

    private static GateGame AnyGame()
    {
        var a = Majik.Bot.Decks.BotDeckCatalog.AllArchetypes.OrderBy(x => x, StringComparer.Ordinal).First();
        return new GateGame(a, a, 0);
    }

    [Fact]
    public async Task AThrowingEventHandler_IsAHandlerFaultSignature_AndTurnsTheGateRed()
    {
        GateGameResult result;
        using (FullGameGateRunner.CaptureHandlerFaults())
        {
            result = await FullGameGateRunner.RunAsync(AnyGame(), maxTurns: 2, HangGuard.Bound,
                configure: f => f.EventBus.Subscribe<TurnStartedEvent>(
                    _ => throw new InvalidOperationException("injected handler fault")));
        }

        var sig = result.Signatures.Keys.Should().ContainSingle(k => k.StartsWith("HandlerFault|")).Subject;
        sig.Should().StartWith("HandlerFault|InvalidOperationException|Majik.Core.",
            "kind | exception type | top Majik frame (the throwing test lambda is skipped)");
        result.Signatures[sig].Should().Contain("TurnStartedEvent").And.Contain("injected handler fault");

        var verdict = FullGameGateRunner.Evaluate(new[] { result }, Array.Empty<string>());
        verdict.Unlisted.Should().ContainSingle(u => u.StartsWith(sig), "an unlisted signature fails the gate");
    }

    [Fact]
    [ExpectsContainedFault] // the faults are the subject
    public async Task AContainedFault_OfTheGamesFlowOnly_IsASignature()
    {
        // #5023 — a game another flow runs at the same time reports its own
        // faults; they are not this game's.
        using var go = new ManualResetEventSlim();
        using var done = new ManualResetEventSlim();
        var otherFlow = new Thread(() =>
        {
            if (!go.Wait(HangGuard.Bound)) return;
            Majik.Core.Game.EngineDiagnostics.Report(new ArgumentException("another game's"), "zz other");
            done.Set();
        });
        otherFlow.Start();
        var reported = false;

        var result = await FullGameGateRunner.RunAsync(AnyGame(), maxTurns: 2, HangGuard.Bound,
            configure: f => f.EventBus.Subscribe<TurnStartedEvent>(_ =>
            {
                if (reported) return;
                reported = true;
                go.Set();
                done.Wait(HangGuard.Bound).Should().BeTrue();
                Majik.Core.Game.EngineDiagnostics.Report(new InvalidOperationException("this game's"), "zz mine");
            }));
        otherFlow.Join();

        var signature = result.Signatures.Should().ContainSingle(s => s.Key.StartsWith("ContainedFault|")).Which;
        signature.Key.Should().StartWith("ContainedFault|InvalidOperationException|");
        signature.Value.Should().Be("zz mine: this game's");
    }

    [Fact]
    public async Task AQuestionTheBotHasNoPolicyFor_IsASignature_AndTheGamePlaysOn()
    {
        var asked = false;
        var result = await FullGameGateRunner.RunAsync(AnyGame(), maxTurns: 2, HangGuard.Bound,
            configure: f => f.EventBus.Subscribe<TurnStartedEvent>(_ =>
            {
                if (asked) return;
                asked = true;
                System.Diagnostics.Trace.TraceWarning(
                    "[bot-no-policy] CardName (String): \"Name a card.\" answered with the default.");
            }));

        result.Turns.Should().Be(2);
        var signature = result.Signatures.Should().ContainSingle().Which;
        signature.Key.Should().Be("BotNoPolicy|CardName (String)", "the prompt's words are detail, not identity");
        signature.Value.Should().Contain("Name a card.");
    }

    [Fact]
    public void AListedSignatureThatNoLongerOccurs_IsVanished_AndTurnsTheGateRed()
    {
        var clean = new GateGameResult(AnyGame(), new Dictionary<string, string>(), TimeSpan.Zero, Turns: 1);

        var verdict = FullGameGateRunner.Evaluate(new[] { clean }, new[] { "ZoneIntegrity|Some Card|Exile+Graveyard" });

        verdict.Unlisted.Should().BeEmpty();
        verdict.Vanished.Should().Equal(new[] { "ZoneIntegrity|Some Card|Exile+Graveyard" },
            "a fixed bug's entry must be removed, so the list cannot go stale and hide a regression");
    }

    [Fact]
    public void CaptureHandlerFaults_RestoresThePreviousHook()
    {
        var previous = GameFacade.OnEventHandlerError;
        Action<Exception, Majik.Core.Events.GameEvent> mine = (_, _) => { };
        GameFacade.OnEventHandlerError = mine;
        try
        {
            using (FullGameGateRunner.CaptureHandlerFaults())
            {
                GameFacade.OnEventHandlerError.Should().NotBeSameAs(mine, "the gate installs its own hook");
                using (FullGameGateRunner.CaptureHandlerFaults()) { }
                GameFacade.OnEventHandlerError.Should().NotBeSameAs(mine, "a nested capture keeps the hook until the outer one ends");
            }
            GameFacade.OnEventHandlerError.Should().BeSameAs(mine);
        }
        finally
        {
            GameFacade.OnEventHandlerError = previous;
        }
    }

    [Fact]
    public void AZoneDesync_WithTheStackOnOneSide_IsKeyedAsStackPlusAny()
    {
        // CR 400.1: a card in two zones at once. A card left in the Stack zone
        // pairs with whatever zone it went to next, which depends on the game
        // path (Battlefield, Graveyard, Exile, Library, Hand), so the other
        // zone is not part of the signature: one bug, one key.
        var game = new TestGame();
        var alice = game.Alice;
        var bob = game.Bob;
        var opal = new Artifact("Mox Opal", "{0}");
        game.Place(alice, opal);
        bob.Zones.Stack.AddCard(opal);

        var dup = ZoneIntegrity.FindDuplicates(new[] { alice, bob }).Should().ContainSingle().Subject;
        dup.Signature.Should().Be("ZoneIntegrity|Mox Opal|Stack+*");
        foreach (var other in new[] { ZoneType.Graveyard, ZoneType.Exile, ZoneType.Library, ZoneType.Hand })
        {
            new ZoneIntegrity.Duplicate(opal, ZoneType.Stack, other).Signature.Should().Be(dup.Signature);
            new ZoneIntegrity.Duplicate(opal, other, ZoneType.Stack).Signature.Should().Be(dup.Signature);
        }
    }

    [Fact]
    public void AZoneDesync_WithAPhasedOutPermanent_IsFound()
    {
        using var game = new TestGame();
        var opal = new Artifact("Mox Opal", "{0}");
        game.Place(game.Alice, opal);
        opal.SetPhasedStatus(new PhasedStatus(game.Alice.Id));
        // Corrupt zone membership without moving the permanent or ending its phased status.
        ((Zone)game.Bob.Zones.Stack).HoldAgain([opal]);

        game.Alice.Zones.Battlefield.GetCards().Should().BeEmpty();
        ZoneIntegrity.FindDuplicates(game.Players).Should().ContainSingle()
            .Which.Signature.Should().Be("ZoneIntegrity|Mox Opal|Stack+*");
    }

    [Fact]
    public void AZoneDesync_OffTheStack_NamesBothZones_InAFixedOrder()
    {
        // Two non-Stack zones keep the exact pair, ordered by name so the scan
        // order cannot change it.
        var opal = new Artifact("Mox Opal", "{0}");
        new ZoneIntegrity.Duplicate(opal, ZoneType.Library, ZoneType.Graveyard).Signature
            .Should().Be("ZoneIntegrity|Mox Opal|Graveyard+Library");
        new ZoneIntegrity.Duplicate(opal, ZoneType.Graveyard, ZoneType.Library).Signature
            .Should().Be("ZoneIntegrity|Mox Opal|Graveyard+Library");
    }

    [Fact]
    public async Task ABoardThatGrowsPastItsLimitRecordsItsMostCommonPermanent()
    {
        var result = await FullGameGateRunner.RunAsync(AnyGame(), maxTurns: 2, HangGuard.Bound,
            permanentLimit: 3,
            configure: facade =>
            {
                var player = facade.Seats[0];
                var source = (Permanent)facade.Place(player, new Artifact("Replicator", "{0}"), ZoneType.Battlefield);
                facade.Place(player, new Artifact("Other", "{0}"), ZoneType.Battlefield);
                facade.EventBus.Subscribe<StepStartedEvent>(step =>
                {
                    if (step.StepType != StepStateType.Upkeep) return;
                    TokenFactory.CreateCopies(source, player, 1, player.Game!.Services.Zones);
                    TokenFactory.CreateCopies(source, player, 1, player.Game!.Services.Zones);
                });
            });

        var growth = Assert.IsType<BoardGrowth>(result.Growth);
        Assert.Equal("Grown|Replicator", growth.Outcome);
        Assert.Equal(4, growth.Permanents);
        Assert.Equal(1, growth.Turn);
        Assert.InRange(growth.Events, 1, result.Events);
        Assert.DoesNotContain(result.Signatures.Keys, key => key.StartsWith("Timeout|", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(10, false)]
    public async Task ABoardThatGrowsFromNothingWithinOneTurnIsALoop(int atFirst, bool loop)
    {
        var result = await FullGameGateRunner.RunAsync(AnyGame(), maxTurns: 2, HangGuard.Bound,
            permanentLimit: 40,
            configure: facade =>
            {
                var player = facade.Seats[0];
                var source = (Permanent)facade.Place(player, new Artifact("Replicator", "{0}"), ZoneType.Battlefield);
                for (var i = 1; i < atFirst; i++) facade.Place(player, new Artifact("Other", "{0}"), ZoneType.Battlefield);
                facade.EventBus.Subscribe<StepStartedEvent>(step =>
                {
                    if (step.StepType != StepStateType.Upkeep) return;
                    for (var i = 0; i < 40; i++) TokenFactory.CreateCopies(source, player, 1, player.Game!.Services.Zones);
                });
            });

        Assert.NotNull(result.Growth);
        Assert.Equal(loop, result.Signatures.ContainsKey(BoardGrowth.WithinOneTurn));
    }

    [Fact]
    public async Task AStalledGameBelowTheLimitStillTimesOut()
    {
        var clock = new FakeTimeProvider();
        var reachedPriority = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var timeout = TimeSpan.FromMinutes(1);
        var running = FullGameGateRunner.RunAsync(AnyGame(), maxTurns: 2, timeout,
            permanentLimit: 2_000, clock: clock,
            configure: facade =>
            {
                foreach (var player in facade.Seats)
                {
                    var seat = SeatProxies.Over<StalledSeat>(null);
                    var stalled = (StalledSeat)(object)seat;
                    stalled.ReachedPriority = reachedPriority;
                    facade.ReplaceAgent(player.Id, seat);
                }
            });

        await reachedPriority.Task.WaitAsync(HangGuard.Bound);
        clock.Advance(timeout);
        var result = await running.WaitAsync(HangGuard.Bound);

        Assert.Null(result.Growth);
        Assert.Contains(result.Signatures.Keys, key => key.StartsWith("Timeout|", StringComparison.Ordinal));
    }

    public class StalledSeat : DispatchProxy
    {
        public TaskCompletionSource ReachedPriority { private get; set; } = null!;

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (method!.Name == nameof(IPlayerAgent.ChoosePriorityActionAsync))
                return WaitForTimeout((CancellationToken)args![1]!);
            return method.Invoke(_script, args);
        }

        private readonly ScriptedAgent _script = new() { PlainAnswers = true };

        private async Task<PriorityAction> WaitForTimeout(CancellationToken ct)
        {
            ReachedPriority.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return PriorityAction.Pass;
        }
    }

    [Fact]
    public async Task AnOrdinaryGameCompletesBelowTheLimit()
    {
        var result = await FullGameGateRunner.RunAsync(AnyGame(), maxTurns: 2, HangGuard.Bound, permanentLimit: 2_000);

        Assert.Equal(2, result.Turns);
        Assert.Null(result.Growth);
        Assert.DoesNotContain(result.Signatures.Keys, key => key.StartsWith("Timeout|", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(10_001, 3, "Draw|LoopSafetyNet|ActionsPerStep")]
    [InlineData(0, 1_001, "Draw|LoopSafetyNet|StackDepth")]
    [ExpectsContainedFault] // the trip is reported as a contained fault; the gate accounts for it
    public async Task ALoopSafetyNetTrip_IsADrawSignature_NamingTheLimit(int actions, int depth, string expected)
    {
        // The engine ends a runaway game as a draw (CR 104.4b) and publishes
        // LoopSafetyNetTrippedEvent (actions = 0 for a stack-depth trip).
        // GameFacade also reports it as a contained fault; the gate keeps only
        // the draw signature, since the exception is built, never thrown, and
        // would read "<no engine frame>".
        var published = false;
        var result = await FullGameGateRunner.RunAsync(AnyGame(), maxTurns: 2, HangGuard.Bound,
            configure: f => f.EventBus.Subscribe<TurnStartedEvent>(_ =>
            {
                if (published) return;
                published = true;
                f.EventBus.Publish(new Majik.Core.Game.LoopSafetyNetTrippedEvent("tripped (test)", actions, depth));
            }));

        result.Signatures.Keys.Should().Equal(expected);
        result.Signatures[expected].Should().Contain("tripped (test)");
    }
}
