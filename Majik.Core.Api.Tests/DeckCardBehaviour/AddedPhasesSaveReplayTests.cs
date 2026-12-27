using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Events;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class AddedPhasesSaveReplayTests
{
    private const StepStateType FirstMain = StepStateType.PreCombatMain;
    private const StepStateType Main = StepStateType.PostCombatMain;
    private const StepStateType Combat = StepStateType.BeginningOfCombat;
    private const StepStateType End = StepStateType.End;

    [Theory]
    [InlineData(2, Combat)]
    [InlineData(2, Main)]
    [InlineData(4, Combat)]
    [InlineData(4, Main)]
    public async Task BothAddedPhasesReplayAndReturnToTheOrdinaryCombat(int seats, StepStateType saveAt)
    {
        var trace = new List<(StepStateType Step, long? CombatGrant)>();
        var table = Position(seats, trace);
        using var facade = table.Facade;
        GameSnapshot? saved = null;
        table.Observe = p =>
        {
            if (p.PlayerId == table.Alice.Id && facade.CurrentPhase == saveAt
                && p.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
                saved ??= facade.SaveSnapshot();
        };
        await table.RunAsync(_ => null);
        Assert.Empty(table.Problems);
        Assert.NotNull(saved);
        Assert.Equal([FirstMain, Combat, Main, Combat, Main, Combat, Main, End], trace.Select(p => p.Step));
        Assert.NotNull(trace[1].CombatGrant);
        Assert.NotNull(trace[3].CombatGrant);
        Assert.NotEqual(trace[1].CombatGrant, trace[3].CombatGrant);
        Assert.Null(trace[5].CombatGrant);

        var rebuiltTrace = new List<(StepStateType Step, long? CombatGrant)>();
        var roundTrip = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        using var restored = await GameFacade.FromSnapshot(roundTrip, () => Position(seats, rebuiltTrace).Facade)
            .WaitAsync(HangGuard.Bound);

        Assert.Equal(saveAt, restored.CurrentPhase);
        Assert.Equal(trace.Take(saveAt == Combat ? 2 : 3), rebuiltTrace);
        Assert.Equal(saved.Log.Select(a => a.Command.GetType()), restored.SaveSnapshot().Log.Select(a => a.Command.GetType()));

        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = restored.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var answering = restored.Seats.Single(s => restored.RemoteAgentOf(s.Id).HasPending).Id;
        while (restored.CurrentPhase != End)
        {
            await restored.SubmitAsync(new PassPriorityCommand { PlayerId = answering }).WaitAsync(HangGuard.Bound);
            var next = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            Assert.Contains(nameof(PassPriorityCommand), next.ExpectedKinds);
            answering = next.PlayerId;
        }
        Assert.Equal(trace, rebuiltTrace);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheActivePlayerCanLeaveDuringAnAddedCombat(int seats)
    {
        var trace = new List<(StepStateType Step, long? CombatGrant)>();
        var table = Position(seats, trace);
        using var facade = table.Facade;
        Task? departure = null;
        table.CancelPrompt = p =>
        {
            if (departure is not null || p.PlayerId != table.Alice.Id || facade.CurrentPhase != Combat
                || !p.ExpectedKinds.Contains(nameof(PassPriorityCommand))) return false;
            departure = facade.ConcedeAsync(table.Alice.Id);
            return true;
        };

        await table.RunAsync(_ => null);

        Assert.Empty(table.Problems);
        Assert.NotNull(departure);
        await departure.WaitAsync(HangGuard.Bound);
        Assert.True(table.Alice.HasLost);
        Assert.Equal(seats == 2 ? [FirstMain, Combat] : [FirstMain, Combat, Main, Combat, Main, Combat, Main, End],
            trace.Select(p => p.Step));
        Assert.Equal(0, facade.Game.Services.Registries.AdditionalCombats.Pending);
    }

    private static LiveTable Position(int seats, List<(StepStateType, long?)> trace)
    {
        var seat = new Seat();
        var table = seats == 2 ? LiveTable.Create(seat, seat) : LiveTable.Create(seat, seat, seat, seat);
        table.KeepOpeningHands = true;
        var queue = table.Facade.Game.Services.Registries.AdditionalCombats;
        // The same phase-anchored instructions run in the original game and the replay.
        table.Facade.EventBus.Subscribe<StepStartedEvent>(e =>
        {
            if (e.StepType is FirstMain or Main or Combat or End) trace.Add((e.StepType, queue.ActiveCombatGrantId));
            if (e.StepType == StepStateType.Upkeep) queue.EnqueueAfterSecondMain();
            if (e.StepType == FirstMain) queue.EnqueueAfterThisMain();
        });
        return table;
    }
}
