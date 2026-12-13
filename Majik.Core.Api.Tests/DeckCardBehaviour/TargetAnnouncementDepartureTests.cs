using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Events;
using Majik.Core.Api.BotReplay;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

[Trait("Category", "DeckCardBehaviour")]
public sealed class TargetAnnouncementDepartureTests
{
    private const int Seed = 3982;

    [Fact]
    public async Task ASecondLossDuringTargetSelectionKeepsBothFiringsIndependent()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Hill Giant"]), new Seat(), new Seat(), new Seat());
        using var facade = table.Facade;
        var source = table.In(table.Alice, ZoneType.Battlefield, "Hill Giant");
        var resolved = new List<Guid>();
        var trigger = new TriggeredAbility(source, table.Alice,
            new EventTriggerCondition<PlayerLostEvent>((loss, ability) =>
            {
                ((TriggeredAbility)ability).SetTriggeringPlayer(loss.Player);
                return true;
            }),
            effects: [new Effect("Remember which player left", rc =>
            {
                resolved.Add(rc.TriggeringPlayer!.Id);
                return ValueTask.CompletedTask;
            })], targetRequests: [new TargetRequest("target creature", 1, 1, [source])]);
        source.AddAbility(trigger);
        facade.Game.Services.Triggers.RegisterTriggeredAbility(trigger);
        Task? first = null, second = null;
        table.CancelPrompt = p =>
        {
            if (first is null && p.ExpectedKinds.Contains(nameof(PassPriorityCommand)))
                first = facade.ConcedeAsync(table.Bob.Id);
            else if (second is null && p.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)))
                second = facade.ConcedeAsync(table.Carol.Id);
            else return false;
            return true;
        };

        await table.RunAsync(_ => null).WaitAsync(HangGuard.Bound);
        table.Problems.Should().BeEmpty();
        await Task.WhenAll(first!, second!).WaitAsync(HangGuard.Bound);
        facade.Game.Departures.Should().HaveCount(2);
        resolved.Should().Equal(table.Carol.Id, table.Bob.Id);
    }

    [Theory]
    [InlineData(true, false, true)]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    [InlineData(false, false, false)]
    public async Task ADepartingOpponentsCreatureCannotBeAcceptedFromTheOutstandingOffer(
        bool raceSubmit, bool atCorrection, bool hasSurvivingTarget)
    {
        using var diagnostics = EngineDiagnostics.Collect();
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var table = ChupacabraTable(hasSurvivingTarget);
        using var facade = table.Facade;
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = facade.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var offer = await ReachChupacabraTrigger(facade, prompts.Reader);
        if (atCorrection)
        {
            for (var i = 0; i < 9; i++)
            {
                await Submit(facade, offer, new ChooseTargetsCommand([]));
                offer = await Next(prompts.Reader);
            }
            offer.Notice.Should().Contain("Grizzly Bears");
        }

        var departed = offer.Candidates!.Single(c => c.Name == "Grizzly Bears").InstanceId;
        var acceptedBefore = facade.Log.Actions.Count(e => e.Command is ChooseTargetsCommand);
        var leaving = facade.ConcedeAsync(table.Bob.Id);
        if (raceSubmit)
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                Submit(facade, offer, new ChooseTargetsCommand([departed])));
        await leaving.WaitAsync(HangGuard.Bound);
        var fresh = await Next(prompts.Reader);

        facade.Log.Actions.Count(e => e.Command is ChooseTargetsCommand).Should().Be(acceptedBefore);
        facade.Log.Actions.Count(e => e.Command is LoggedDeparture).Should().Be(1);
        facade.Game.Departures.Should().ContainSingle(d => d.Player == table.Bob);
        table.Bob.Zones.Battlefield.GetCards().Should().BeEmpty();
        if (hasSurvivingTarget)
        {
            fresh.ExpectedKinds.Should().Contain(nameof(ChooseTargetsCommand));
            var elves = fresh.Candidates.Should().ContainSingle().Subject;
            elves.Name.Should().Be("Llanowar Elves");
            (fresh.Notice ?? "").Should().NotContain("Grizzly Bears");
            if (atCorrection) fresh.Notice.Should().Contain("Llanowar Elves");
            await Submit(facade, fresh, new ChooseTargetsCommand([elves.InstanceId]));
        }
        else
        {
            fresh.ExpectedKinds.Should().Contain(nameof(PassPriorityCommand));
            await Submit(facade, fresh, new PassPriorityCommand());
        }

        await Finish(facade, prompts.Reader);
        if (hasSurvivingTarget)
            table.Carol.Zones.Graveyard.GetCards().Should().ContainSingle(c => c.Name == "Llanowar Elves");

        diagnostics.Faults.Should().BeEmpty();
        var saved = facade.SaveSnapshot();
        var json = System.Text.Json.JsonSerializer.Serialize(saved);
        var roundTrip = System.Text.Json.JsonSerializer.Deserialize<GameSnapshot>(json)!;
        using var replay = await GameFacade.FromSnapshot(roundTrip, () => ChupacabraTable(hasSurvivingTarget).Facade)
            .WaitAsync(HangGuard.Bound);
        replay.Game.Departures.Should().ContainSingle();
        replay.Log.Actions.Select(e => e.Command.GetType()).Should().Equal(saved.Log.Select(e => e.Command.GetType()));
        StateOf(replay).Should().Be(StateOf(facade));
    }

    [Fact]
    public async Task ADependentSlotRestartsFromTheLostPlayerAndOffersTheReturnedCreature()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Hill Giant"]),
            new Seat(Battlefield: ["Grizzly Bears", "Banishing Light"]),
            new Seat(Battlefield: ["Llanowar Elves"], Graveyard: ["Raging Goblin"]));
        using var facade = table.Facade;
        var light = (Permanent)table.In(table.Bob, ZoneType.Battlefield, "Banishing Light");
        var returned = (Card)table.In(table.Carol, ZoneType.Graveyard, "Raging Goblin");
        facade.Game.Services.Zones.MoveCard(returned, ZoneType.Graveyard, ZoneType.Exile);
        light.LiveState.ReturnsOnDeparture = [new(returned, table.Carol, ZoneType.Battlefield, TrackedObject.Of(returned))];
        var original = returned.Ref;
        AddUpkeepTrigger(table,
            new TargetRequest("target opponent", 1, 1, []),
            new TargetRequest("target creature that player controls", 1, 1, [], ControlledByRequest: 0));
        Task? leaving = null;
        var announced = new List<TargetsChosenEvent>();
        facade.EventBus.Subscribe<TargetsChosenEvent>(announced.Add);
        table.CancelPrompt = p =>
        {
            if (leaving is not null || p.Candidates?.Any(c => c.Name == "Grizzly Bears") != true) return false;
            leaving = facade.ConcedeAsync(table.Bob.Id);
            return true;
        };
        table.TargetAnswer = p => new ChooseTargetsCommand(
            p.PlayerCandidates is { Count: > 0 } ? [leaving is null ? table.Bob.Id : table.Carol.Id] : [returned.InstanceId]);

        await table.RunAsync(_ => null).WaitAsync(HangGuard.Bound);
        await leaving!.WaitAsync(HangGuard.Bound);
        table.Problems.Should().BeEmpty();
        var prompts = table.Prompts.Where(p => p.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))).ToList();
        prompts.Should().HaveCount(4);
        prompts[2].PlayerCandidates!.Select(p => p.Id).Should().Equal(table.Carol.Id);
        prompts[3].Candidates!.Select(c => c.Name).Should().Contain(["Llanowar Elves", "Raging Goblin"]);
        returned.Ref.Should().NotBe(original);
        announced.Should().ContainSingle();
        facade.Game.Departures.Should().ContainSingle();
        facade.Log.Actions.Count(e => e.Command is ChooseTargetsCommand).Should().Be(3);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AFixedPoolLosesItsOnlyTarget(bool optional)
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Hill Giant"]),
            new Seat(Battlefield: ["Grizzly Bears"]), new Seat());
        using var facade = table.Facade;
        var bear = table.In(table.Bob, ZoneType.Battlefield, "Grizzly Bears");
        var resolves = 0;
        AddUpkeepTrigger(table, [new TargetRequest("target creature", optional ? 0 : 1, 1, [bear])],
            new Effect("Count this firing", _ => { resolves++; return ValueTask.CompletedTask; }));
        Task? leaving = null;
        table.CancelPrompt = p =>
        {
            if (leaving is not null || p.Candidates?.Any(c => c.Name == "Grizzly Bears") != true) return false;
            leaving = facade.ConcedeAsync(table.Bob.Id);
            return true;
        };

        await table.RunAsync(_ => null).WaitAsync(HangGuard.Bound);
        await leaving!.WaitAsync(HangGuard.Bound);
        table.Problems.Should().BeEmpty();
        resolves.Should().Be(optional ? 1 : 0);
        facade.Game.Departures.Should().ContainSingle();
        facade.Log.Actions.Should().NotContain(e => e.Command is ChooseTargetsCommand);
    }

    [Fact]
    public async Task TheDivisionIsAskedAgainForTheRebuiltTargets()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Hill Giant"]),
            new Seat(Battlefield: ["Grizzly Bears"]),
            new Seat(Battlefield: ["Llanowar Elves", "Raging Goblin"]));
        using var facade = table.Facade;
        var bear = table.In(table.Bob, ZoneType.Battlefield, "Grizzly Bears");
        var elves = table.In(table.Carol, ZoneType.Battlefield, "Llanowar Elves");
        var goblin = table.In(table.Carol, ZoneType.Battlefield, "Raging Goblin");
        IReadOnlyList<DamageAllocation>? allocations = null;
        AddUpkeepTrigger(table, [new TargetRequest("target creature", 2, 2, [bear, elves, goblin])],
            new Effect("Read the announced division", rc => { allocations = rc.DamageDivision; return ValueTask.CompletedTask; }),
            new DamageDivisionSpec(3));
        Task? leaving = null;
        table.CancelPrompt = p =>
        {
            if (leaving is not null || p.DamageDivisionView is null) return false;
            leaving = facade.ConcedeAsync(table.Bob.Id);
            return true;
        };
        table.TargetAnswer = _ => new ChooseTargetsCommand([leaving is null ? bear.InstanceId : goblin.InstanceId, elves.InstanceId]);
        table.DivisionAnswer = _ => new ChooseDamageDivisionCommand([new(goblin.InstanceId, 1), new(elves.InstanceId, 2)]);

        await table.RunAsync(_ => null).WaitAsync(HangGuard.Bound);
        await leaving!.WaitAsync(HangGuard.Bound);
        table.Problems.Should().BeEmpty();
        var divisions = table.Prompts.Where(p => p.DamageDivisionView is not null).ToList();
        divisions.Should().HaveCount(2);
        divisions[1].DamageDivisionView!.Targets.Select(t => t.TargetId).Should().Equal(goblin.InstanceId, elves.InstanceId);
        allocations!.Select(a => (a.Target, a.Amount)).Should().Equal((goblin, 1), (elves, 2));
        facade.Log.Actions.Count(e => e.Command is ChooseDamageDivisionCommand).Should().Be(1);
    }

    [Fact]
    public async Task OrderingWaitDropsTheDepartedControllersExtractedFirings()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Hill Giant"]),
            new Seat(Battlefield: ["Grizzly Bears"]), new Seat());
        using var facade = table.Facade;
        var resolutions = new List<string>();
        AddUpkeepTrigger(table, [], new Effect("First", _ => { resolutions.Add("first"); return ValueTask.CompletedTask; }));
        AddUpkeepTrigger(table, [], new Effect("Second", _ => { resolutions.Add("second"); return ValueTask.CompletedTask; }));
        var bear = table.In(table.Bob, ZoneType.Battlefield, "Grizzly Bears");
        var doomed = new TriggeredAbility(bear, table.Bob, Triggers.OnStepBegin(table.Alice, StepStateType.Upkeep),
            effects: [new Effect("Gone", _ => { resolutions.Add("gone"); return ValueTask.CompletedTask; })]);
        bear.AddAbility(doomed);
        facade.Game.Services.Triggers.RegisterTriggeredAbility(doomed);
        Task? leaving = null;
        table.CancelPrompt = p =>
        {
            if (leaving is not null || !p.ExpectedKinds.Contains(nameof(OrderTriggersCommand))) return false;
            leaving = facade.ConcedeAsync(table.Bob.Id);
            return true;
        };

        await table.RunAsync(_ => null).WaitAsync(HangGuard.Bound);
        await leaving!.WaitAsync(HangGuard.Bound);
        table.Problems.Should().BeEmpty();
        resolutions.Should().BeEquivalentTo(["first", "second"]);
        facade.Game.Departures.Should().ContainSingle();
        facade.Log.Actions.Count(e => e.Command is OrderTriggersCommand).Should().Be(1);
        table.Prompts.Count(p => p.ExpectedKinds.Contains(nameof(OrderTriggersCommand))).Should().Be(2);
    }

    [Fact]
    public async Task TheModeOfferLosesTheModeWithNoLegalTarget()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Hill Giant"]),
            new Seat(Battlefield: ["Grizzly Bears"]), new Seat());
        using var facade = table.Facade;
        var bear = table.In(table.Bob, ZoneType.Battlefield, "Grizzly Bears");
        IReadOnlyList<int>? chosen = null;
        AddUpkeepTrigger(table, [new TargetRequest("target creature", 0, 1, [bear], PrintedMinTargets: 1, ModeIndex: 0)],
            new Effect("Read the announced mode", rc => { chosen = rc.ChosenModes; return ValueTask.CompletedTask; }),
            modes: new ModeRequest(["Choose a target creature", "Choose no targets"]));
        Task? leaving = null;
        table.CancelPrompt = p =>
        {
            if (leaving is not null || p.ModeOptions is null) return false;
            leaving = facade.ConcedeAsync(table.Bob.Id);
            return true;
        };

        await table.RunAsync(_ => null).WaitAsync(HangGuard.Bound);
        await leaving!.WaitAsync(HangGuard.Bound);
        table.Problems.Should().BeEmpty();
        var modes = table.Prompts.Where(p => p.ModeOptions is not null).ToList();
        modes.Should().HaveCount(2);
        modes[0].ModeOptions![0].IsChoosable.Should().BeTrue();
        modes[1].ModeOptions![0].IsChoosable.Should().BeFalse();
        chosen.Should().Equal(1);
        facade.Log.Actions.Should().NotContain(e => e.Command is ChooseTargetsCommand);
    }

    [Fact]
    public async Task AnAcceptedLastPickIsLoggedButRecheckedBeforeTheTriggerIsPushed()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var table = ChupacabraTable(hasSurvivingTarget: true);
        using var facade = table.Facade;
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = facade.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var announced = new List<TargetsChosenEvent>();
        facade.EventBus.Subscribe<TargetsChosenEvent>(announced.Add);
        var offer = await ReachChupacabraTrigger(facade, prompts.Reader);
        var bears = offer.Candidates!.Single(c => c.Name == "Grizzly Bears");
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var remote = facade.RemoteAgentOf(offer.PlayerId);
        remote.BeforeAnswerPickupForTest = () =>
        {
            remote.BeforeAnswerPickupForTest = null;
            held.SetResult();
            return release.Task;
        };
        var accepted = Submit(facade, offer, new ChooseTargetsCommand([bears.InstanceId]));
        await held.Task.WaitAsync(HangGuard.Bound);
        var leaving = facade.ConcedeAsync(table.Bob.Id);
        release.SetResult();
        await Task.WhenAll(accepted, leaving).WaitAsync(HangGuard.Bound);

        var fresh = await Next(prompts.Reader);
        var elves = fresh.Candidates.Should().ContainSingle().Subject;
        elves.Name.Should().Be("Llanowar Elves");
        announced.Should().BeEmpty();
        facade.Log.Actions.Select(e => e.Command).TakeLast(2).Select(c => c.GetType())
            .Should().Equal(typeof(ChooseTargetsCommand), typeof(LoggedDeparture));
        await Submit(facade, fresh, new ChooseTargetsCommand([elves.InstanceId]));
        await Finish(facade, prompts.Reader);
        announced.Should().ContainSingle();

        using var replay = await GameFacade.FromSnapshot(facade.SaveSnapshot(), () => ChupacabraTable(true).Facade)
            .WaitAsync(HangGuard.Bound);
        StateOf(replay).Should().Be(StateOf(facade));
    }

    [Fact]
    public async Task ADepartureDuringBotAppendReplaysTheAcceptedTargetBeforeTheLoss()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        static LiveTable MakeTable()
        {
            var table = LiveTable.Create(new Seat(Battlefield: ["Hill Giant"]),
                new Seat(Battlefield: ["Grizzly Bears"]), new Seat(Battlefield: ["Llanowar Elves"]));
            AddUpkeepTrigger(table, new TargetRequest("target creature", 1, 1,
                [table.In(table.Bob, ZoneType.Battlefield, "Grizzly Bears"),
                 table.In(table.Carol, ZoneType.Battlefield, "Llanowar Elves")]));
            return table;
        }

        var live = MakeTable();
        using var facade = live.Facade;
        var records = new List<BotDecisionRecord>();
        var appending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        facade.ReplaceAgent(live.Alice.Id, new RecordingPlayerAgent(new DeterministicBotAgent(), async record =>
        {
            records.Add(record);
            if (record.Kind == BotDecisionKind.Targets && appending.TrySetResult())
                await release.Task;
        }));
        var following = new TaskCompletionSource<PromptDto>(TaskCreationOptions.RunContinuationsAsynchronously);
        var left = false;
        facade.EventBus.Subscribe<PlayerLostEvent>(_ => left = true);
        live.CancelPrompt = prompt => left && following.TrySetResult(prompt);
        var run = live.RunAsync(_ => null);
        try
        {
            await appending.Task.WaitAsync(HangGuard.Bound);
            var leaving = facade.ConcedeAsync(live.Bob.Id);
            release.TrySetResult();
            await leaving.WaitAsync(HangGuard.Bound);
            (await following.Task.WaitAsync(HangGuard.Bound)).PlayerId.Should().Be(live.Carol.Id);
            records.Count(record => record.Kind == BotDecisionKind.Targets).Should().Be(2);

            var saved = facade.SaveSnapshot();
            var marker = saved.Log.Select(e => e.Command).OfType<LoggedDeparture>().Should().ContainSingle().Subject;
            marker.Input.Point.Attempt.Should().Be(1);
            var script = new ScriptedPlayerAgent(records);
            using var replay = await GameFacade.Rehydrate(() =>
            {
                var table = MakeTable();
                table.Facade.ReplaceAgent(table.Alice.Id, script);
                return table.Facade;
            }, Seed, saved.Log, saved.EngineBuildId).WaitAsync(HangGuard.Bound);
            script.Exhausted.Should().BeTrue();
            StateOf(replay).Should().Be(StateOf(facade));
        }
        finally
        {
            release.TrySetResult();
            if (following.Task.IsCompletedSuccessfully)
            {
                var prompt = await following.Task;
                await Submit(facade, prompt, Answer(facade, prompt));
                await run.WaitAsync(HangGuard.Bound);
            }
        }
    }

    private static string StateOf(GameFacade facade) =>
        System.Text.RegularExpressions.Regex.Replace(
            StateFingerprint.Of(facade.Seats, facade.Game.Services.Stack, facade.Game.Services.Triggers.PendingCount),
            "#[0-9a-f]{6}(?![0-9a-f])", "#");

    private static void AddUpkeepTrigger(LiveTable table, params TargetRequest[] requests) =>
        AddUpkeepTrigger(table, requests, new Effect("Finish this firing", _ => ValueTask.CompletedTask));

    private static void AddUpkeepTrigger(LiveTable table, TargetRequest[] requests, Effect effect,
        DamageDivisionSpec? division = null, ModeRequest? modes = null)
    {
        var source = table.In(table.Alice, ZoneType.Battlefield, "Hill Giant");
        var trigger = new TriggeredAbility(source, table.Alice, Triggers.OnStepBegin(table.Alice, StepStateType.Upkeep),
            effects: [effect], targetRequests: requests, modeRequest: modes, damageDivision: division);
        source.AddAbility(trigger);
        table.Facade.Game.Services.Triggers.RegisterTriggeredAbility(trigger);
    }

    private static LiveTable ChupacabraTable(bool hasSurvivingTarget) => LiveTable.Create(
        new Seat(Hand: ["Ravenous Chupacabra"], Battlefield: ["Swamp", "Swamp", "Swamp", "Swamp"]),
        new Seat(Battlefield: ["Grizzly Bears"]),
        new Seat(Battlefield: hasSurvivingTarget ? ["Llanowar Elves"] : []));

    private static async Task<PromptDto> ReachChupacabraTrigger(GameFacade facade, ChannelReader<PromptDto> prompts)
    {
        await facade.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var cast = false;
        while (true)
        {
            var prompt = await Next(prompts);
            if (prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))) return prompt;
            if (!cast && prompt.PlayerId == facade.Alice.Id && prompt.ExpectedKinds.Contains(nameof(CastSpellCommand)))
            {
                cast = true;
                await Submit(facade, prompt, LiveTable.Cast(facade.Alice.Zones.Hand.GetCards().Single(c => c.Name == "Ravenous Chupacabra")));
            }
            else
                await Submit(facade, prompt, Answer(facade, prompt));
        }
    }

    private static async Task Finish(GameFacade facade, ChannelReader<PromptDto> prompts)
    {
        var finished = facade.FullGameTask!;
        while (!finished.IsCompleted)
        {
            var ready = prompts.WaitToReadAsync().AsTask();
            if (await Task.WhenAny(ready, finished).WaitAsync(HangGuard.Bound) == finished) break;
            var prompt = await Next(prompts);
            await Submit(facade, prompt, Answer(facade, prompt));
        }
        await finished.WaitAsync(HangGuard.Bound);
    }

    private static GameCommand Answer(GameFacade facade, PromptDto prompt)
    {
        if (prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))) return new ChooseManaCommand([]);
        if (prompt.ExpectedKinds.Contains(nameof(DeclareAttackersCommand))) return new DeclareAttackersCommand([]);
        return SnapshotReplayTests.NextCommand(facade, prompt);
    }

    private static Task<PromptDto> Next(ChannelReader<PromptDto> prompts) =>
        prompts.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static Task Submit(GameFacade facade, PromptDto prompt, GameCommand command) =>
        facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
}
