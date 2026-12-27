using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class AttackerUntapPhasePairReplayTests
{
    private const StepStateType Main = StepStateType.PostCombatMain;
    private const StepStateType Combat = StepStateType.BeginningOfCombat;
    private const StepStateType End = StepStateType.End;

    [Theory]
    [InlineData(2, Main)]
    [InlineData(4, Combat)]
    public async Task ReplayingACastKeepsTheBookedOrRunningPair(int seats, StepStateType saveAt)
    {
        var trace = new List<(StepStateType Step, long? Grant)>();
        var table = Position(seats, trace);
        using var facade = table.Facade;
        var spell = Assert.Single(table.Alice.Zones.Hand.CardsView, card => card.Name == "Relentless Assault");
        var cast = false;
        GameSnapshot? saved = null;
        SandboxGame? fork = null;
        table.Observe = prompt =>
        {
            if (saved is null && prompt.PlayerId == table.Alice.Id && facade.CurrentPhase == saveAt
                && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))
                && (saveAt == Main ? facade.Game.Services.Registries.AdditionalCombats.Pending == 1
                    : facade.Game.Services.Registries.AdditionalCombats.ActiveCombatGrantId is not null))
            {
                saved = facade.SaveSnapshot();
                fork = SandboxGame.From(facade.Seats, new GameRandom(45),
                    _ => new ScriptedAgent { PlainAnswers = true }, facade.LiveStack, facade.Game.Services.TurnState);
            }
        };
        await table.RunAsync(prompt =>
        {
            if (cast || facade.CurrentPhase != Main || prompt.LegalActions?.CastOptions?.Any(o => o.CardInstanceId == spell.InstanceId) != true)
                return null;
            cast = true;
            return LiveTable.Cast(spell);
        });
        Assert.Empty(table.Problems);
        Assert.NotNull(saved);
        Assert.Equal([Combat, Main, Combat, Main, End], trace.Select(p => p.Step));
        Assert.NotNull(trace[2].Grant);
        Assert.Equal(ZoneType.Graveyard, spell.Zone);

        Assert.NotNull(fork);
        var forkedPhases = new List<StepStateType>();
        fork.Bus.Subscribe<StepStartedEvent>(e =>
        {
            if (e.StepType is Main or Combat or End) forkedPhases.Add(e.StepType);
        });
        await fork.ResumeAsync(saveAt.ToPhaseStateType(), fork.State.PlayerFor(table.Alice), 1, 1, within: saveAt)
            .WaitAsync(HangGuard.Bound);
        Assert.Equal(saveAt == Main ? [Combat, Main, End] : [Main, End], forkedPhases);
        Assert.Equal(0, fork.Game.Services.Registries.AdditionalCombats.Pending);

        var replayedTrace = new List<(StepStateType Step, long? Grant)>();
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        using var replayed = await GameFacade.FromSnapshot(snapshot, () => Position(seats, replayedTrace).Facade)
            .WaitAsync(HangGuard.Bound);
        Assert.Equal(saveAt, replayed.CurrentPhase);
        Assert.Equal(trace.Take(saveAt == Main ? 2 : 3), replayedTrace);
        Assert.Equal(saved.Log.Select(entry => entry.Command.GetType()),
            replayed.SaveSnapshot().Log.Select(entry => entry.Command.GetType()));

        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = replayed.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var answering = replayed.Seats.Single(seat => replayed.RemoteAgentOf(seat.Id).HasPending).Id;
        while (replayed.CurrentPhase != End)
        {
            await replayed.SubmitAsync(new PassPriorityCommand { PlayerId = answering }).WaitAsync(HangGuard.Bound);
            var next = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            Assert.Contains(nameof(PassPriorityCommand), next.ExpectedKinds);
            answering = next.PlayerId;
        }
        Assert.Equal(trace, replayedTrace);
        Assert.Contains(replayed.Alice.Zones.Graveyard.CardsView, card => card.Name == spell.Name);
    }

    private static LiveTable Position(int seats, List<(StepStateType, long?)> trace)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(45));
        var alice = new Seat(Hand: ["Relentless Assault"], Battlefield: ["Mountain", "Mountain", "Mountain", "Mountain"]);
        var opponent = new Seat();
        var table = seats == 2 ? LiveTable.Create(alice, opponent) : LiveTable.Create(alice, opponent, opponent, opponent);
        table.KeepOpeningHands = true;
        var queue = table.Facade.Game.Services.Registries.AdditionalCombats;
        table.Facade.EventBus.Subscribe<StepStartedEvent>(e =>
        {
            if (e.StepType is Main or Combat or End) trace.Add((e.StepType, queue.ActiveCombatGrantId));
        });
        return table;
    }
}
