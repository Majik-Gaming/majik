using System.Text.Json;
using System.Threading.Channels;
using Majik.Bot;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class RevealTopCountersStateTests
{
    internal const string Ambassador = "Ambassador K'Ehleyr";
    internal const string Enforcer = "Selvala's Enforcer";
    private const int Seed = 6602;

    [Fact]
    public async Task DrawReplacementAndDepartureKeepTheRevealedCount()
    {
        using var game = new TestGame(new(Deck: ["Forest", "Forest", "Forest", "Forest", "Forest"]),
            new(Deck: ["Grizzly Bears"]), new(Deck: ["Air Elemental"]));
        game.SetTurn(game.Alice);
        var source = (Permanent)game.Place(game.Alice, Ambassador);
        var imp = game.Place(game.Alice, "Stinkweed Imp", ZoneType.Graveyard);
        var agent = new WaitingDredge();
        game.SetAgent(game.Alice, agent);
        var draws = game.Record<CardDrawnEvent>();
        var top = game.Alice.Zones.Library.CardsView[0];

        var resolution = game.BeginStepAsync(StateMachine.StepStateType.BeginningOfCombat);
        try
        {
            Assert.Same(agent.Asked.Task, await Task.WhenAny(agent.Asked.Task, resolution).WaitAsync(HangGuard.Bound));
            Assert.True(SeatCardView.Of(game.Bob, top).MayKnowFace);
            Assert.Equal(0, source.Counters.Count(CounterType.PlusOnePlusOne));
            var fork = GameStateCloner.Clone(game.Players);
            var nested = GameStateCloner.Clone(fork.Players);
            Assert.False(SeatCardView.Of(nested.Players[1], nested.CardMap[top.InstanceId]).MayKnowFace);
            Assert.True(SeatCardView.Of(game.Bob, top).MayKnowFace);
            game.Game.Leave(game.Bob, LeaveReason.Conceded);
        }
        finally
        {
            agent.Answer.TrySetResult(true);
        }

        await resolution.WaitAsync(HangGuard.Bound);
        Assert.Same(game.Carol, Assert.Single(draws).Player);
        Assert.Equal(ZoneType.Hand, imp.Zone);
        Assert.Equal(2, source.Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Fact]
    public async Task AFacadeSaveDuringDredgeReplaysTheDrawBeforeTheCounters()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = ReplayPosition();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var prompt = await Next(prompts);
        for (var attempt = 0; prompt.YesNoView?.Question.StartsWith("Dredge", StringComparison.Ordinal) != true; attempt++)
        {
            Assert.True(attempt < 50);
            prompt = await Answer(live, prompts, prompt, SnapshotReplayTests.NextCommand(live, prompt));
        }

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var restoredPrompts = Channel.CreateUnbounded<PromptDto>();
        using var restored = await GameFacade.FromSnapshot(snapshot, ReplayPosition,
            facade => facade.SubscribePrompts(next => restoredPrompts.Writer.TryWrite(next))).WaitAsync(HangGuard.Bound);
        var replayPrompt = await Next(restoredPrompts);
        while (restoredPrompts.Reader.TryRead(out var later)) replayPrompt = later;

        Assert.Equal(prompt.YesNoView, replayPrompt.YesNoView);
        var reveal = Assert.IsAssignableFrom<Card>(live.Bob.Zones.Library.CardsView[0]);
        Assert.True(SeatCardView.Of(live.Alice, reveal).MayKnowFace);
        Assert.False(SeatCardView.Of(live.Alice, live.Bob.Zones.Library.CardsView[1]).MayKnowFace);
        await Answer(live, prompts, prompt, new ChooseYesNoCommand(true));
        await Answer(restored, restoredPrompts, replayPrompt, new ChooseYesNoCommand(true));

        Assert.Equal(1, CapturedCounters(live));
        Assert.Equal(1, CapturedCounters(restored));
        Assert.Equal(StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount, includeStackIdentity: true),
            StateFingerprint.Of(restored.Seats, restored.LiveStack, restored.Triggers.PendingCount, includeStackIdentity: true));
        Assert.False(SeatCardView.Of(live.Alice, live.Bob.Zones.Library.CardsView[0]).MayKnowFace);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheBotAttacksWithTheGrownVigilantCreature(bool shipped)
    {
        using var game = new TestGame(new(Deck: ["Grizzly Bears", "Grizzly Bears", "Forest"]),
            new(Deck: ["Air Elemental", "Island"]));
        var creature = (Permanent)game.Place(game.Alice, Ambassador);
        creature.ClearSummoningSickness();
        game.Place(game.Bob, "Hill Giant");
        game.SetAgent(game.Alice, shipped ? BotSeat.Create(game.Alice, "Combat fixture", seed: Seed) : new HeuristicBotAgent());
        var attacks = game.Record<CreatureAttacksEvent>();
        await game.RunTurnAsync(game.Alice);
        Assert.Same(creature, Assert.Single(attacks).Attacker);
        Assert.Equal(4, creature.GetEffectivePower());
        Assert.False(creature.IsTapped);
    }

    [Fact]
    public async Task AnEnforcerAndItsCloneRevealDifferentTopsInTheLiveGameAndTheNestedFork()
    {
        using var game = new TestGame(new(Deck: ["Grizzly Bears", "Air Elemental"]),
            new(Deck: ["Forest", "Grizzly Bears"]));
        game.SetTurn(game.Alice);
        var original = await game.EnterAsync(game.Alice, Enforcer);
        game.Script(game.Bob).QueueFromPile(original);
        var clone = await game.EnterAsync(game.Bob, "Clone");
        SandboxGame? parent = null;
        game.Script(game.Alice).QueuePriorityAt(StateMachine.StepStateType.PreCombatMain, _ =>
        {
            Assert.Equal(2, game.Services.Stack.Count);
            parent = SandboxGame.From(game.Players, new GameRandom(Seed), _ => new ScriptedAgent { PlainAnswers = true },
                game.Services.Stack, game.Services.TurnState, game.Services.Cards);
            Assert.True(parent.State.IsComplete);
            return PriorityAction.Pass;
        });

        await game.ResolveAsync();

        var fork = Assert.IsType<SandboxGame>(parent);
        var nested = SandboxGame.From(fork.Game.Players, new GameRandom(Seed), _ => new ScriptedAgent { PlainAnswers = true },
            fork.Game.Services.Stack, fork.Game.Services.TurnState, fork.Game.Services.Cards);
        Assert.True(nested.State.IsComplete);
        using (nested.UncheckedDriver.Open()) await nested.UncheckedDriver.PriorityRoundAsync();
        Assert.Equal(2, Count(original));
        Assert.Equal(1, Count(clone));
        Assert.Equal(2, Count(nested.State.CardMap[original.InstanceId]));
        Assert.Equal(1, Count(nested.State.CardMap[clone.InstanceId]));
        Assert.Equal(0, Count(fork.State.CardMap[original.InstanceId]));
        Assert.Equal(0, Count(fork.State.CardMap[clone.InstanceId]));

        static int Count(ICard card) => Assert.IsAssignableFrom<Permanent>(card).Counters.Count(CounterType.PlusOnePlusOne);
    }

    [Fact]
    public async Task FiveSeatsAndOneHundredTriggersCountEveryTopOnce()
    {
        const int firings = 100;
        var lands = new TestSeat(Deck: [.. Enumerable.Repeat("Forest", firings)]);
        var bears = new TestSeat(Deck: [.. Enumerable.Repeat("Grizzly Bears", firings)]);
        using var game = new TestGame(lands, bears, bears, dave: bears, erin: bears);
        game.SetTurn(game.Alice);
        var source = (Permanent)game.Place(game.Alice, Ambassador);
        var reveals = game.Record<CardRevealedEvent>();

        for (var i = 0; i < firings; i++)
            await game.BeginStepAsync(StateMachine.StepStateType.BeginningOfCombat);

        Assert.Equal(firings * 5, reveals.Count);
        Assert.Equal(firings * 4, source.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.All(reveals, e => Assert.False(HiddenZoneReveals.HasGrants(e.Card)));
        Assert.All(game.Players, player => Assert.False(player.HasLost));
    }

    private static int CapturedCounters(GameFacade facade) =>
        Assert.IsAssignableFrom<Permanent>(facade.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == Ambassador))
            .Counters.Count(CounterType.PlusOnePlusOne);

    private static GameFacade ReplayPosition()
    {
        var repo = EmbeddedCardRepository.Shared;
        SeatSetup Seat(string name, string baseCard) => new(name,
            Enumerable.Range(0, 24).Select(_ => DeckCardShellBuilder.Build(repo.GetByName(baseCard)!)).ToArray());
        var facade = GameFacade.Create(new GameSetup([Seat("Alice", "Forest"), Seat("Bob", "Air Elemental")], repo, new GameOptions()));
        facade.Game.Place(facade.Alice, facade.Game.CreateCard(facade.Alice, Ambassador), ZoneType.Battlefield);
        facade.Game.Place(facade.Alice, facade.Game.CreateCard(facade.Alice, "Stinkweed Imp"), ZoneType.Graveyard);
        return facade;
    }

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade facade, Channel<PromptDto> prompts, PromptDto prompt, GameCommand command)
    {
        await facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }

    private sealed class WaitingDredge : StubAgent, IPlayerAgent
    {
        internal TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<bool> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<PriorityAction> ChoosePriorityActionAsync(GameContext ctx, CancellationToken ct) =>
            Task.FromResult(PriorityAction.Pass);

        public Task<bool> ChooseOptionalAsync(string question, BotIntent intent, string? sourceCardName, CancellationToken ct)
        {
            Assert.Equal("Stinkweed Imp", sourceCardName);
            Asked.TrySetResult();
            return Answer.Task.WaitAsync(ct);
        }
    }
}
