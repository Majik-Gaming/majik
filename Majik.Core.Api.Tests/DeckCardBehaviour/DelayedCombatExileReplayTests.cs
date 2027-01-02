using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class DelayedCombatExileReplayTests
{
    [Theory]
    [InlineData("Geist of Saint Traft", "Angel Token")]
    [InlineData("Kari Zev, Skyship Raider", "Ragavan")]
    public Task ReplayRestoresTheDelayedRegistrationAndExilesTheSameToken(string card, string token) =>
        Replay(card, token, ZoneType.Exile);

    [Fact]
    public Task ReplayResumesWithTheReturnAbilityOnTheStack() =>
        Replay("Grizzly Bears", "Grizzly Bears", ZoneType.Hand, blocker: "Wall of Tears");

    [Fact]
    public Task ReplayResumesDuringTheDelayedReturnsReplacementChoice() =>
        Replay("Grizzly Bears", "Grizzly Bears", ZoneType.Exile, blocker: "Wall of Tears", replaceReturn: true);

    private static async Task Replay(string attacker, string named, ZoneType destination, string? blocker = null,
        bool replaceReturn = false)
    {
        const int seed = 5112;
        using var stop = new CancellationTokenSource();
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var livePrompts = Channel.CreateUnbounded<PromptDto>();
        using var liveSub = live.SubscribePrompts(p => livePrompts.Writer.TryWrite(p));
        var liveMoves = new List<ObjectRef>();
        ObserveMove(live, liveMoves);
        try
        {
            await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed), ct: stop.Token);
            var prompt = await Next(livePrompts);
            var saveAt = blocker is null ? StepStateType.DeclareBlockers : StepStateType.EndOfCombat;
            while (live.CurrentPhase != saveAt || replaceReturn && live.LiveStack.CurrentlyResolving is null)
                prompt = await Answer(live, livePrompts, prompt, blocker);
            var expected = Registration(live);
            var saved = live.SaveSnapshot();

            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            var replayMoves = new List<ObjectRef>();
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            using var replay = await GameFacade.FromSnapshot(saved, Position, facade =>
            {
                ObserveMove(facade, replayMoves);
                facade.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p));
            }, ct: stop.Token).WaitAsync(HangGuard.Bound);
            var resumed = await Next(replayPrompts);
            while (replayPrompts.Reader.TryRead(out var later)) resumed = later;
            Assert.Equal(expected, Registration(replay));
            if (replaceReturn) Assert.Equal(prompt.ModeOptions, resumed.ModeOptions);

            await AdvancePastCombat(live, livePrompts, prompt);
            await AdvancePastCombat(replay, replayPrompts, resumed);
            Assert.Equal(expected.Named, Assert.Single(liveMoves));
            Assert.Equal(expected.Named, Assert.Single(replayMoves));
            Assert.Equal(StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount),
                StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount));
        }
        finally
        {
            await stop.CancelAsync();
        }

        GameFacade Position()
        {
            var facade = LiveTable.Create(new Seat(Battlefield: [attacker]),
                new Seat(Battlefield: blocker is null ? [] : [blocker])).Facade;
            if (replaceReturn)
                foreach (var to in new[] { ZoneType.Exile, ZoneType.Library })
                    facade.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                        (move, _) => move.FromZone == ZoneType.Battlefield && move.ToZone == ZoneType.Hand
                            && move.Card.Name == named,
                        (move, _) => move with { ToZone = to },
                        tag: $"Move to {to}"));
            return facade;
        }

        (int? Slot, ObjectRef? Source, ObjectRef Named) Registration(GameFacade facade)
        {
            var delayed = blocker is null ? Assert.Single(facade.Triggers.Registered.OfType<DelayedTriggeredAbility>())
                : Assert.IsType<DelayedTriggeredAbility>(
                    replaceReturn ? facade.LiveStack.CurrentlyResolving : facade.LiveStack.Top);
            var tracked = Assert.Single(delayed.About.Named);
            Assert.Equal(named, tracked.Current?.Name);
            return (delayed.ReplayTriggerSlot, delayed.CreationSource.Object, tracked.Ref);
        }

        void ObserveMove(GameFacade facade, List<ObjectRef> exits) => facade.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (e is { FromZone: ZoneType.Battlefield, ObjectThatLeft: { } before }
                && e.ToZone == destination && e.Card.Name == named) exits.Add(before);
        });
    }

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade facade, Channel<PromptDto> prompts, PromptDto prompt,
        string? blocker = null)
    {
        var command = blocker is not null && prompt.ExpectedKinds.Contains(nameof(DeclareBlockersCommand))
            ? new DeclareBlockersCommand([new(
                facade.Bob.Zones.Battlefield.GetCards().Single(card => card.Name == blocker).InstanceId,
                facade.Alice.Zones.Battlefield.GetCards().Single(card => card.Name == "Grizzly Bears").InstanceId)])
            : prompt.ModeOptions is { Count: 2 } modes
                ? new ChooseModeCommand(Assert.Single(modes, mode => mode.Text.Contains("Move to Exile", StringComparison.Ordinal)).Index)
                : SnapshotReplayTests.NextCommand(facade, prompt);
        await facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }

    private static async Task AdvancePastCombat(GameFacade facade, Channel<PromptDto> prompts, PromptDto prompt)
    {
        while (facade.CurrentPhase != StepStateType.PostCombatMain)
            prompt = await Answer(facade, prompts, prompt);
    }
}
