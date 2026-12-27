using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Mana;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class ProducedManaStaysInAGameTests
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(4, true)]
    public async Task TheSaveRestoresTheChoiceOrFloatingManaAndTheSameLaterStepPrompts(int seats, bool whileChoosing)
    {
        const int seed = 352986158;
        GameFacade Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var owner = new Seat(Battlefield: [Quartermaster], Hand: ["Llanowar Elves"]);
            return (seats == 2 ? LiveTable.Create(owner, new Seat())
                : LiveTable.Create(owner, new Seat(), new Seat(), new Seat())).Facade;
        }

        using var stop = new CancellationTokenSource(HangGuard.Bound);
        using var live = Position();
        var livePrompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => livePrompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed), ct: stop.Token);

        var offer = await Next(livePrompts);
        while (whileChoosing ? offer.ChoiceOptions?.Any(option => option.Label == "Green") != true
            : live.CurrentPhase != StepStateType.DeclareBlockers)
            offer = await Answer(live, livePrompts, offer);
        if (whileChoosing) Assert.True(live.Alice.ManaPool.IsEmpty);
        else Assert.Equal(ManaDuration.Turn, Assert.Single(live.Alice.ManaPool.Units).Lasts);

        var save = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(save, Position,
            facade => facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt)), stop.Token).WaitAsync(stop.Token);
        var restored = await Next(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var newer)) restored = newer;
        Assert.Equal(live.Alice.ManaPool, replay.Alice.ManaPool);
        if (whileChoosing)
        {
            Assert.Equal(offer.ChoiceOptions, restored.ChoiceOptions);
            offer = await Answer(live, livePrompts, offer);
            restored = await Answer(replay, replayPrompts, restored);
        }

        Assert.Equal(await ThroughMain(live, livePrompts, offer), await ThroughMain(replay, replayPrompts, restored));
        Assert.Equal(StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount),
            StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount));

        Task<PromptDto> Next(Channel<PromptDto> prompts) => prompts.Reader.ReadAsync(stop.Token).AsTask();

        async Task<PromptDto> Answer(GameFacade facade, Channel<PromptDto> prompts, PromptDto prompt)
        {
            var color = prompt.ChoiceOptions?.FirstOrDefault(option => option.Label == "Green");
            var command = color is null ? SnapshotReplayTests.NextCommand(facade, prompt)
                : new ChoiceCommand(prompt.ChoiceView!.Kind, [color.Id]);
            await facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }, stop.Token).WaitAsync(stop.Token);
            return await Next(prompts);
        }

        async Task<string[]> ThroughMain(GameFacade facade, Channel<PromptDto> prompts, PromptDto prompt)
        {
            var trace = new List<string>();
            while (true)
            {
                Assert.Equal(ManaColor.Green, Assert.Single(facade.Alice.ManaPool.Units).Color);
                trace.Add($"{facade.CurrentPhase}/{prompt.PlayerId}/{string.Join(',', prompt.ExpectedKinds)}");
                if (facade.CurrentPhase == StepStateType.PostCombatMain) return [.. trace];
                prompt = await Answer(facade, prompts, prompt);
            }
        }
    }

    [Fact]
    public async Task AStackForkCanChooseADifferentColorAndAPoolForkKeepsTheDuration()
    {
        using var game = Table();
        var you = game.Alice;
        var source = (Permanent)game.Place(you, Quartermaster);
        source.ClearSummoningSickness();
        var script = game.Script(you);
        script.QueueAttackers(new CombatPlan([new AttackerDeclaration(source, game.Bob)]));
        script.QueueChoice(_ => [ManaColor.Green]);
        SandboxGame? onStack = null;
        SandboxGame? inPool = null;
        script.QueuePriorityAt(StepStateType.DeclareAttackers, _ =>
        {
            onStack = Fork();
            return PriorityAction.Pass;
        });
        game.Services.EventBus.Subscribe<StepStartedEvent>(step =>
        {
            if (step.StepType == StepStateType.PostCombatMain) inPool = Fork();
        });

        await game.RunTurnAsync(you);

        Assert.NotNull(onStack);
        Assert.NotNull(inPool);
        Assert.True(onStack.State.IsComplete);
        Assert.True(inPool.State.IsComplete);
        Assert.True(onStack.Game.Players[0].ManaPool.IsEmpty);
        var held = Assert.Single(inPool.Game.Players[0].ManaPool.Units);
        Assert.Equal((ManaColor.Green, ManaDuration.Turn), (held.Color, held.Lasts));
        using (onStack.Driver.Open()) await onStack.Driver.PriorityRoundAsync();
        var different = Assert.Single(onStack.Game.Players[0].ManaPool.Units);
        Assert.Equal((ManaColor.Blue, ManaDuration.Turn), (different.Color, different.Lasts));
        Assert.Equal(held, Assert.Single(inPool.Game.Players[0].ManaPool.Units));
        Assert.True(you.ManaPool.IsEmpty);

        SandboxGame Fork() => SandboxGame.From(game.Players, new GameRandom(91), _ =>
        {
            var agent = new ScriptedAgent { PlainAnswers = true };
            agent.QueueChoice(_ => [ManaColor.Blue]);
            return agent;
        }, game.Services.Stack, game.Services.TurnState, game.Services.Cards!);
    }
}
