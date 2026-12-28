using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CopiesForOtherPlayersInAGameTests
{
    [Fact]
    public async Task EachSagaCopyAsksItsCreatorForAChapter()
    {
        const string saga = "The Elder Dragon War";
        var table = LiveTable.Create(
            new Seat(Hand: [SpellName], Battlefield: ["Plains", "Island", "Wastes", "Wastes", "Wastes"]),
            new Seat(Battlefield: [saga]), new Seat(), new Seat());
        using var game = table.Facade;
        table.TargetOrder.Enqueue(table.In(table.Bob, ZoneType.Battlefield, saga).InstanceId);
        table.Observe = prompt =>
        {
            if (prompt.Label?.Contains("Read ahead", StringComparison.Ordinal) == true)
                table.ModeAnswer = prompt.PlayerId == game.Seats[2].Id ? 1 : 0;
        };

        await table.RunAsync(table.InMain(() => LiveTable.Cast(table.In(table.Alice, ZoneType.Hand, SpellName))));

        Assert.Empty(table.Problems);
        var choices = table.Prompts.Where(prompt => prompt.Label?.Contains("Read ahead", StringComparison.Ordinal) == true);
        Assert.Equal(game.Seats.Where(player => player != table.Bob).Select(player => player.Id),
            choices.Select(prompt => prompt.PlayerId));
        Assert.Equal(new[] { 1, 2, 1 }, game.Seats.SelectMany(Tokens).Select(token => token.SagaState!.LoreCounters));
    }

    [Fact]
    public async Task ACreatorCanLeaveDuringTheirChoice()
    {
        using var game = Table(4);
        await ScenarioKit.PutReplacement(game, game.Carol, "Parallel Lives");
        AddOneFor(game.Services.Replacements, game.Carol);
        var original = game.Place(game.Bob, "Serra Angel");
        await ScenarioKit.Cast(game, game.Alice, SpellName, "3WU", original);

        var choice = new DeferredOrder();
        game.SetAgent(game.Carol, choice);
        var resolving = game.ResolveAsync();
        try
        {
            Assert.Same(choice.Asked.Task, await Task.WhenAny(choice.Asked.Task, resolving).WaitAsync(HangGuard.Bound));
            Assert.Equal(ZoneType.Exile, original.Zone);
            Assert.Empty(game.Players.SelectMany(Tokens));
            _ = game.Game.ConcedeWhenNextChecked(game.Carol);
        }
        finally
        {
            choice.Answer.TrySetResult(0);
        }
        await resolving.WaitAsync(HangGuard.Bound);

        Assert.True(game.Carol.HasLost);
        Assert.Empty(Tokens(game.Carol));
        Assert.Single(Tokens(game.Alice));
        Assert.Single(Tokens(game.Players[3]));
    }

    [Fact]
    public async Task ACreatorWhoAlreadyChoseCanLeaveDuringTheNextCreatorsChoice()
    {
        using var game = Table(4);
        var earlier = game.Carol;
        var later = game.Players[3];
        foreach (var creator in new[] { earlier, later })
        {
            await ScenarioKit.PutReplacement(game, creator, "Parallel Lives");
            AddOneFor(game.Services.Replacements, creator);
        }
        game.Script(earlier).QueueReplacementOrder(0);
        var original = game.Place(game.Bob, "Glorious Anthem");
        await ScenarioKit.Cast(game, game.Alice, SpellName, "3WU", original);
        var moves = game.Record<CardMovedEvent>();

        var choice = new DeferredOrder();
        game.SetAgent(later, choice);
        var resolving = game.ResolveAsync();
        try
        {
            Assert.Same(choice.Asked.Task, await Task.WhenAny(choice.Asked.Task, resolving).WaitAsync(HangGuard.Bound));
            Assert.Contains(game.Services.Effects.RegisteredEffects, EarlierTokenEffect);
            Assert.Empty(game.Players.SelectMany(Tokens));
            _ = game.Game.ConcedeWhenNextChecked(earlier);
        }
        finally
        {
            choice.Answer.TrySetResult(0);
        }
        await resolving.WaitAsync(HangGuard.Bound);

        Assert.True(earlier.HasLost);
        Assert.DoesNotContain(moves, move => move.ToZone == ZoneType.Battlefield
            && move.Card is Permanent { IsToken: true } token && token.Owner == earlier);
        Assert.DoesNotContain(game.Services.Effects.RegisteredEffects, EarlierTokenEffect);
        Assert.Single(Tokens(game.Alice));
        Assert.NotEmpty(Tokens(later));

        bool EarlierTokenEffect(ContinuousEffect effect) =>
            effect is IDefinedEffect { Anchor: { IsToken: true } token } && token.Owner == earlier;
    }

    [Fact]
    public async Task ForksOfTheStackCanChooseDifferentReplacementOrders()
    {
        using var game = Table(4);
        await ScenarioKit.PutReplacement(game, game.Carol, "Parallel Lives");
        var original = game.Place(game.Bob, "Serra Angel");
        await ScenarioKit.Cast(game, game.Alice, SpellName, "3WU", original);

        foreach (var (order, copies) in new[] { (0, 4), (1, 3) })
        {
            var fork = SandboxGame.From(game.Players, new GameRandom(91), _ =>
            {
                var script = new ScriptedAgent { PlainAnswers = true };
                script.QueueReplacementOrder(order);
                return script;
            }, game.Services.Stack, game.Context().TurnState, game.Services.Cards);
            Assert.True(fork.State.IsComplete);
            AddOneFor(fork.Game.Services.Replacements, fork.Game.Players[2]);
            using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();

            Assert.Equal(copies, Tokens(fork.Game.Players[2]).Count());
            Assert.Single(Tokens(fork.Game.Players[0]));
            Assert.Single(Tokens(fork.Game.Players[3]));
        }

        Assert.True(((Permanent)original).IsPresentOnBattlefield);
        await game.ResolveAsync();
        Assert.Equal(2, Tokens(game.Carol).Count());
    }

    [Fact]
    public async Task AGameSavedAtTheReplacementChoiceReplaysTheSameEntryBatch()
    {
        const int seed = 311;
        static GameFacade Position()
        {
            var game = LiveTable.Create(
                new Seat(Hand: [SpellName], Battlefield: ["Plains", "Island", "Wastes", "Wastes", "Wastes"]),
                new Seat(Battlefield: ["Serra Angel"]),
                new Seat(Battlefield: ["Parallel Lives"]), new Seat()).Facade;
            AddOneFor(game.Services.Replacements, game.Seats[2]);
            return game;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var watching = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var entries = Entries(live);
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var prompt = await Next(prompts);
        while (prompt.ModeOptions is not { Count: 2 })
        {
            var spell = live.Alice.Zones.Hand.CardsView.FirstOrDefault(card => card.Name == SpellName);
            var command = prompt switch
            {
                { TargetsView: { MinTargets: 1 } } =>
                    new ChooseTargetsCommand([live.Seats[1].Zones.Battlefield.CardsView.Single().InstanceId]),
                _ when prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) => new ChooseManaCommand([]),
                _ when prompt.PlayerId == live.Alice.Id && spell is not null
                    && prompt.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true => LiveTable.Cast(spell),
                _ => SnapshotReplayTests.NextCommand(live, prompt),
            };
            prompt = await Answer(live, prompts, prompt, command);
        }
        Assert.Equal(live.Seats[2].Id, prompt.PlayerId);
        Assert.Empty(entries);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var expected = await Finish(live, prompts, prompt);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var repeated = Channel.CreateUnbounded<PromptDto>();
        List<ObjectRef> restoredEntries = [];
        using var replay = await GameFacade.FromSnapshot(saved, Position, facade =>
        {
            facade.SubscribePrompts(next => repeated.Writer.TryWrite(next));
            restoredEntries = Entries(facade);
        }).WaitAsync(HangGuard.Bound);
        var restored = await Next(repeated);
        while (repeated.Reader.TryRead(out var newer)) restored = newer;
        Assert.Equal(prompt.ModeOptions, restored.ModeOptions);
        Assert.Equal(expected, await Finish(replay, repeated, restored));
        Assert.Equal(entries, restoredEntries);
        Assert.Equal(6, entries.Count);
    }

    private static List<ObjectRef> Entries(GameFacade game)
    {
        List<ObjectRef> entries = [];
        game.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.ToZone == ZoneType.Battlefield && move.Card is Permanent { IsToken: true } card)
                entries.Add(card.Ref);
        });
        return entries;
    }

    private static async Task<string> Finish(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt)
    {
        var order = prompt.ChoiceView is { } choice
            ? (GameCommand)new ChoiceCommand(choice.Kind, [prompt.ChoiceOptions![0].Id])
            : new ChooseModeCommand(0);
        prompt = await Answer(game, prompts, prompt, order);
        while (!game.LiveStack.IsEmpty) prompt = await Answer(game, prompts, prompt, new PassPriorityCommand());
        return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }

    private static void AddOneFor(ReplacementBus replacements, Player creator) =>
        replacements.Register(new LambdaReplacement<TokenCreationIntent>(
            (intent, _) => intent.Controller == creator, (intent, _) => intent with { Count = intent.Count + 1 },
            tag: "Add one token"));

    private sealed class DeferredOrder : StubAgent, IPlayerAgent
    {
        internal TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<int> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<PriorityAction> ChoosePriorityActionAsync(GameContext context, CancellationToken ct) =>
            Task.FromResult(PriorityAction.Pass);

        public Task<int> ChooseReplacementOrderAsync(GameContext context, IReadOnlyList<string> options, CancellationToken ct)
        {
            Assert.Equal(2, options.Count);
            Asked.TrySetResult();
            return Answer.Task.WaitAsync(ct);
        }
    }
}
