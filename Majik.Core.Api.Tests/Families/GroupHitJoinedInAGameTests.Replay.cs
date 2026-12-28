using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class GroupHitJoinedInAGameTests
{
    [Fact]
    public async Task TokenCreationWaitsForTheDrawChoice()
    {
        using var game = Seats(4);
        game.Place(game.Alice, Janeway);
        var attacker = Officer(game, "Officer");
        var choice = new DeferredDraw();
        var moved = game.Record<CardMovedEvent>();
        await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
        await ScenarioKit.PutReplacement(game, game.Alice, "Parallel Lives");
        game.Script(game.Alice).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            game.Place(game.Alice, "Stinkweed Imp", ZoneType.Graveyard);
            game.SetAgent(game.Alice, choice);
            return PriorityAction.Pass;
        });
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));

        var turn = game.RunTurnAsync(game.Alice);
        try
        {
            Assert.Same(choice.Asked.Task, await Task.WhenAny(turn, choice.Asked.Task).WaitAsync(HangGuard.Bound));
            Assert.Single(game.Alice.Zones.Hand.GetCards());
            Assert.Empty(OfficerTokens(game.Alice));
        }
        finally
        {
            choice.Answer.TrySetResult(true);
        }
        await turn.WaitAsync(HangGuard.Bound);

        Assert.Equal(4, moved.Count(move => move.ToZone == ZoneType.Battlefield && move.Card.Name == "Officer Token"));
        Assert.Contains(game.Alice.Zones.Hand.GetCards(), card => card.Name == "Stinkweed Imp");
    }

    [Fact]
    public async Task TheControllerCanConcedeDuringTokenReplacement()
    {
        using var game = Seats(4);
        game.Place(game.Alice, Janeway);
        var attacker = Officer(game, "Officer");
        var moved = game.Record<CardMovedEvent>();
        var choice = new DeferredTokenReplacement();
        await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
        game.Services.Replacements.Register(new LambdaReplacement<TokenCreationIntent>(
            (intent, _) => intent.Controller == game.Alice,
            (intent, _) => intent with { Count = intent.Count + 1 }, tag: "Add one token"));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.CombatDamage, _ =>
        {
            game.SetAgent(game.Alice, choice);
            return PriorityAction.Pass;
        });
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new(attacker, game.Bob)]));

        var turn = game.RunTurnAsync(game.Alice);
        try
        {
            Assert.Same(choice.Asked.Task, await Task.WhenAny(turn, choice.Asked.Task).WaitAsync(HangGuard.Bound));
            Assert.Equal(2, game.Alice.Zones.Hand.Count);
            Assert.Empty(OfficerTokens(game.Alice));
            _ = game.Game.ConcedeWhenNextChecked(game.Alice);
        }
        finally
        {
            choice.Answer.TrySetResult(0);
        }
        await turn.WaitAsync(HangGuard.Bound);

        Assert.True(game.Alice.HasLost);
        Assert.DoesNotContain(moved, move => move.ToZone == ZoneType.Battlefield && move.Card.Name == "Officer Token");
    }

    private sealed class DeferredTokenReplacement : StubAgent, IPlayerAgent
    {
        public TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<int> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<PriorityAction> ChoosePriorityActionAsync(GameContext ctx, CancellationToken ct) =>
            Task.FromResult(PriorityAction.Pass);

        public Task<int> ChooseReplacementOrderAsync(GameContext ctx, IReadOnlyList<string> options, CancellationToken ct)
        {
            Assert.Equal(2, options.Count);
            Asked.TrySetResult();
            return Answer.Task.WaitAsync(ct);
        }
    }

    private sealed class DeferredDraw : StubAgent, IPlayerAgent
    {
        public TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<bool> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<PriorityAction> ChoosePriorityActionAsync(GameContext ctx, CancellationToken ct) =>
            Task.FromResult(PriorityAction.Pass);

        public Task<bool> ChooseOptionalAsync(string question, BotIntent intent, string? sourceCardName, CancellationToken ct)
        {
            Assert.Equal("Stinkweed Imp", sourceCardName);
            Asked.TrySetResult();
            return Answer.Task.WaitAsync(ct);
        }
    }

    [Fact]
    public async Task AQueuedGroupHitSurvivesSaveAndReplay()
    {
        const int seed = 349027376;
        static GameFacade Position() => LiveTable.Create(
            new Seat(Battlefield: [Janeway]), new Seat(), new Seat(), new Seat()).Facade;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));

        var source = Assert.Single(live.Alice.Zones.Battlefield.GetCards());
        var offer = await Next(prompts);
        while (live.LiveStack.Top is not TriggeredAbility)
        {
            var command = offer.AttackOptions?.Any(option => option.AttackerId == source.InstanceId) == true
                ? new DeclareAttackersCommand([new(source.InstanceId, live.Seats[3].Id)])
                : SnapshotReplayTests.NextCommand(live, offer);
            offer = await Answer(live, prompts, offer, command);
        }

        var firing = Assert.IsType<TriggeredAbility>(live.LiveStack.Top);
        Assert.Equal(3, firing.TriggeringAmount);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            facade => facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var newer)) restored = newer;
        var restoredFiring = Assert.IsType<TriggeredAbility>(replay.LiveStack.Top);
        Assert.Equal((firing.Id, firing.SourceObject, firing.TriggeringAmount, firing.TriggeringPlayer?.Id),
            (restoredFiring.Id, restoredFiring.SourceObject, restoredFiring.TriggeringAmount, restoredFiring.TriggeringPlayer?.Id));

        Assert.Equal(await Finish(live, prompts, offer), await Finish(replay, replayPrompts, restored));

        static Task<PromptDto> Next(Channel<PromptDto> queue) => queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static async Task<PromptDto> Answer(GameFacade facade, Channel<PromptDto> queue, PromptDto prompt, GameCommand command)
        {
            await facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            return await Next(queue);
        }

        static async Task<string> Finish(GameFacade facade, Channel<PromptDto> queue, PromptDto prompt)
        {
            var hand = facade.Alice.Zones.Hand.Count;
            var observed = new List<string>();
            facade.Game.Services.EventBus.Subscribe<CardDrawnEvent>(draw => observed.Add(draw.Card.Name));
            facade.Game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
            {
                if (move.ToZone == ZoneType.Battlefield) observed.Add(move.Card.Name);
            });
            while (facade.LiveStack.Count > 0)
                prompt = await Answer(facade, queue, prompt, new PassPriorityCommand());
            Assert.Equal(hand + 1, facade.Alice.Zones.Hand.Count);
            Assert.Single(OfficerTokens(facade.Alice));
            Assert.Equal(2, observed.Count);
            Assert.Equal("Officer Token", observed[1]);
            return string.Join("|", observed.Append(StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount)));
        }
    }
}
