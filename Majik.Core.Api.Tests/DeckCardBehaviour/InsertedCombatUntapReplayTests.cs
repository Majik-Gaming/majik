using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.Families;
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

public sealed class InsertedCombatUntapReplayTests
{
    private const StepStateType Combat = StepStateType.BeginningOfCombat;
    private const StepStateType Main = StepStateType.PostCombatMain;
    private const StepStateType End = StepStateType.End;

    [Theory]
    [InlineData(2, Main, false)]
    [InlineData(4, Combat, false)]
    [InlineData(4, Main, true)]
    public async Task TheBoundTriggerSurvivesForkAndReplay(int seats, StepStateType saveAt, bool afterCombat)
    {
        var trace = new List<(StepStateType Step, long? Grant, bool Tapped)>();
        var table = Position(seats, trace);
        using var facade = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, InsertedCombatUntapInAGameTests.WorldAtWar);
        var attacker = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Hill Giant");
        var schedule = facade.Game.Services.Registries.AdditionalCombats;
        table.AttackAnswer = prompt => new DeclareAttackersCommand(
            prompt.PlayerId == table.Alice.Id && schedule.ActiveCombatGrantId is null
                ? [new AttackerDeclarationDto(attacker.InstanceId, table.Bob.Id)] : []);
        GameSnapshot? saved = null;
        SandboxGame? fork = null;
        table.Observe = prompt =>
        {
            if (saved is not null || prompt.PlayerId != table.Alice.Id || facade.CurrentPhase != saveAt
                || spell.Zone != ZoneType.Exile || !prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))
                || (saveAt == Main && schedule.Pending != (afterCombat ? 0 : 1))
                || (saveAt == Combat && schedule.ActiveCombatGrantId is null))
                return;

            saved = facade.SaveSnapshot();
            fork = SandboxGame.From(facade.Seats, new GameRandom(45),
                _ => new ScriptedAgent { PlainAnswers = true }, facade.LiveStack, facade.Game.Services.TurnState);
            Assert.Equal(afterCombat, !attacker.IsTapped);
            Assert.Equal(saveAt == Combat, facade.LiveStack.Top is TriggeredAbility { Program: TriggerProgram.InsertedCombatUntapProgram });
        };

        var cast = false;
        await table.RunAsync(prompt =>
        {
            if (cast || facade.CurrentPhase != StepStateType.PreCombatMain
                || prompt.LegalActions?.CastOptions?.Any(o => o.CardInstanceId == spell.InstanceId) != true)
                return null;
            cast = true;
            return LiveTable.Cast(spell);
        });

        Assert.Empty(table.Problems);
        Assert.NotNull(saved);
        Assert.NotNull(fork);
        Assert.Equal([(Combat, null, false), (Main, null, true), (Combat, 1L, true),
            (Main, null, false), (End, null, false)], trace);
        Assert.Equal(17, table.Bob.LifeTotal);

        var forkedAlice = fork.State.PlayerFor(table.Alice);
        var forkedAttacker = Assert.IsAssignableFrom<Permanent>(Assert.Single(forkedAlice.Zones.Battlefield.CardsView,
            card => card.Name == "Hill Giant"));
        Assert.Equal(afterCombat, !forkedAttacker.IsTapped);
        await fork.ResumeAsync(saveAt.ToPhaseStateType(), forkedAlice, 1, 1, within: saveAt).WaitAsync(HangGuard.Bound);
        Assert.False(forkedAttacker.IsTapped);
        Assert.Equal(0, fork.Game.Services.Registries.AdditionalCombats.Pending);
        Assert.DoesNotContain(fork.Game.Services.Triggers.WaitingOrDelayed,
            a => a is TriggeredAbility { Program: TriggerProgram.InsertedCombatUntapProgram });
        Assert.False(attacker.IsTapped);

        var rebuiltTrace = new List<(StepStateType Step, long? Grant, bool Tapped)>();
        var roundTrip = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(saved))!;
        using var replayed = await GameFacade.FromSnapshot(roundTrip, () => Position(seats, rebuiltTrace).Facade)
            .WaitAsync(HangGuard.Bound);
        Assert.Equal(saveAt, replayed.CurrentPhase);
        Assert.Equal(trace.Take(afterCombat ? 4 : saveAt == Main ? 2 : 3), rebuiltTrace);
        Assert.Equal(saved.Log.Select(entry => entry.Command.GetType()),
            replayed.SaveSnapshot().Log.Select(entry => entry.Command.GetType()));

        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = replayed.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        GameCommand answer = new PassPriorityCommand
        {
            PlayerId = replayed.Seats.Single(seat => replayed.RemoteAgentOf(seat.Id).HasPending).Id,
        };
        while (replayed.CurrentPhase != End)
        {
            await replayed.SubmitAsync(answer).WaitAsync(HangGuard.Bound);
            var next = await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            answer = next.ExpectedKinds.Contains(nameof(DeclareAttackersCommand))
                ? new DeclareAttackersCommand([]) { PlayerId = next.PlayerId }
                : new PassPriorityCommand { PlayerId = next.PlayerId };
        }
        Assert.Equal(trace, rebuiltTrace);
        Assert.Equal(table.Bob.LifeTotal, replayed.Bob.LifeTotal);
    }

    [Fact]
    public async Task ReplayKeepsTheCombatWhenItsTriggerControllerLeaves()
    {
        var trace = new List<(StepStateType Step, long? Grant, bool Tapped)>();
        var table = Position(4, trace);
        using var facade = table.Facade;
        var spell = table.In(table.Alice, ZoneType.Hand, InsertedCombatUntapInAGameTests.WorldAtWar);
        var schedule = facade.Game.Services.Registries.AdditionalCombats;
        var cast = false;
        Task? departure = null;
        GameSnapshot? saved = null;
        table.CancelPrompt = prompt =>
        {
            if (departure is not null || prompt.PlayerId != table.Alice.Id || facade.CurrentPhase != Main
                || schedule.Pending != 1 || spell.Zone != ZoneType.Exile) return false;
            departure = facade.ConcedeAsync(table.Alice.Id);
            return true;
        };
        table.Observe = prompt =>
        {
            if (table.Alice.HasLost && facade.CurrentPhase == Combat && schedule.ActiveCombatGrantId is not null
                && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
                saved ??= facade.SaveSnapshot();
        };
        await table.RunAsync(prompt =>
        {
            if (cast || facade.CurrentPhase != StepStateType.PreCombatMain
                || prompt.LegalActions?.CastOptions?.Any(o => o.CardInstanceId == spell.InstanceId) != true)
                return null;
            cast = true;
            return LiveTable.Cast(spell);
        });

        Assert.Empty(table.Problems);
        Assert.NotNull(departure);
        await departure.WaitAsync(HangGuard.Bound);
        Assert.NotNull(saved);
        Assert.True(table.Alice.HasLost);
        Assert.Contains(trace, item => item.Step == Combat && item.Grant == 1L);

        var rebuiltTrace = new List<(StepStateType Step, long? Grant, bool Tapped)>();
        using var replayed = await GameFacade.FromSnapshot(saved, () => Position(4, rebuiltTrace).Facade)
            .WaitAsync(HangGuard.Bound);
        Assert.True(replayed.Alice.HasLost);
        Assert.Equal(Combat, replayed.CurrentPhase);
        Assert.Equal(1L, replayed.Game.Services.Registries.AdditionalCombats.ActiveCombatGrantId);
        Assert.True(replayed.LiveStack.IsEmpty);
        Assert.DoesNotContain(replayed.Game.Services.Triggers.WaitingOrDelayed,
            a => a is TriggeredAbility { Program: TriggerProgram.InsertedCombatUntapProgram });
        Assert.Equal(trace.Take(3), rebuiltTrace);
    }

    private static LiveTable Position(int seats, List<(StepStateType, long?, bool)> trace)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(45));
        var alice = new Seat(Hand: [InsertedCombatUntapInAGameTests.WorldAtWar],
            Battlefield: ["Hill Giant", "Mountain", "Mountain", "Mountain", "Mountain", "Mountain"]);
        var opponent = new Seat();
        var table = seats == 2 ? LiveTable.Create(alice, opponent) : LiveTable.Create(alice, opponent, opponent, opponent);
        table.KeepOpeningHands = true;
        var attacker = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Hill Giant");
        var schedule = table.Facade.Game.Services.Registries.AdditionalCombats;
        table.Facade.EventBus.Subscribe<StepStartedEvent>(e =>
        {
            if (e.StepType is Combat or Main or End) trace.Add((e.StepType, schedule.ActiveCombatGrantId, attacker.IsTapped));
        });
        return table;
    }
}
