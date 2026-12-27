using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class TokensForExiledCreaturesInAGameTests
{
    [Fact]
    [SecondEffectCase]
    public async Task ACreatorCanLeaveDuringTheReplacementChoice()
    {
        using var game = Table(4);
        var bob = game.Place(game.Bob, "Grizzly Bears");
        var carol = game.Place(game.Carol, "Ornithopter");
        CompetingReplacements(game);
        await Cast(game, bob, carol);
        var choice = new DeferredReplacementChoice();
        game.SetAgent(game.Carol, choice);

        var resolving = game.ResolveAsync();
        try
        {
            Assert.Same(choice.Asked.Task, await Task.WhenAny(resolving, choice.Asked.Task).WaitAsync(HangGuard.Bound));
            Assert.Equal(ZoneType.Exile, bob.Zone);
            Assert.Equal(ZoneType.Exile, carol.Zone);
            Assert.Empty(Boars(game.Bob));
            Assert.Empty(Boars(game.Carol));
            _ = game.Game.ConcedeWhenNextChecked(game.Carol);
        }
        finally
        {
            choice.Answer.TrySetResult(0);
        }
        await resolving.WaitAsync(HangGuard.Bound);
        Assert.True(game.Carol.HasLost);
        Assert.Single(Boars(game.Bob));
        Assert.Empty(Boars(game.Carol));
    }

    [Fact]
    public async Task AStackedSpellAndItsNestedForkChooseReplacementOrdersIndependently()
    {
        using var game = Table(4);
        game.Place(game.Carol, "Parallel Lives");
        var target = game.Place(game.Carol, "Grizzly Bears");
        await Cast(game, target);
        var first = Fork(game.Game, 0);
        var nested = Fork(first.Game, 1);
        foreach (var (fork, count) in new[] { (first, 4), (nested, 3) })
        {
            Assert.True(fork.State.IsComplete);
            var creator = fork.Game.Players[2];
            fork.Game.Services.Replacements.Register(new LambdaReplacement<TokenCreationIntent>(
                (intent, _) => intent.Controller == creator, (intent, _) => intent with { Count = intent.Count + 1 },
                tag: "Add one token"));
            using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
            Assert.Equal(count, Boars(creator).Count());
        }
        Assert.Empty(Boars(game.Carol));
        Assert.Equal(ZoneType.Battlefield, target.Zone);
        await game.ResolveAsync();
        Assert.Equal(2, Boars(game.Carol).Count());

        static SandboxGame Fork(Majik.Core.Game.Game source, int first) =>
            SandboxGame.From(source.Players, new GameRandom(1), _ =>
            {
                var script = new ScriptedAgent { PlainAnswers = true };
                script.QueueReplacementOrder(first);
                return script;
            }, source.Services.Stack, source.Services.TurnState, EmbeddedCardRepository.Shared);
    }

    [Fact]
    public async Task SavesBeforeExileAndAtTokenReplacementReplayTheSameBatch()
    {
        const int seed = 562;
        static GameFacade Position()
        {
            var game = LiveTable.Create(
                new Seat(Hand: [Name], Battlefield: ["Island", "Island", "Island", "Island"]),
                new Seat(Battlefield: ["Serra Angel", "Parallel Lives"]),
                new Seat(Battlefield: ["Grizzly Bears"]), new Seat()).Facade;
            var creator = game.Bob;
            game.Services.Replacements.Register(new LambdaReplacement<TokenCreationIntent>(
                (intent, _) => intent.Controller == creator, (intent, _) => intent with { Count = intent.Count + 1 },
                tag: "Add one token"));
            return game;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var observing = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var liveEntries = new List<ObjectRef>();
        RecordEntries(live, liveEntries);
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var prompt = await Next(prompts);
        while (live.LiveStack.IsEmpty)
        {
            var spell = live.Alice.Zones.Hand.CardsView.FirstOrDefault(card => card.Name == Name);
            GameCommand command = prompt switch
            {
                _ when prompt.ExpectedKinds.Contains(nameof(ChooseXCommand)) => new ChooseXCommand(2),
                { TargetsView: { MinTargets: 2 }, Candidates: { } candidates } =>
                    new ChooseTargetsCommand(candidates.Select(candidate => candidate.InstanceId).ToArray()),
                _ when prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) => new ChooseManaCommand([]),
                _ when prompt.PlayerId == live.Alice.Id && spell is not null
                    && prompt.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true => LiveTable.Cast(spell),
                _ => SnapshotReplayTests.NextCommand(live, prompt),
            };
            prompt = await Answer(live, prompts, prompt, command);
        }

        var stacked = Save(live);
        var choice = await AtReplacement(live, prompts, prompt);
        Assert.True(live.Bob.Id == choice.PlayerId,
            $"{live.Seats.Single(player => player.Id == choice.PlayerId).Name} received {choice.Label} "
            + $"({string.Join(", ", choice.ChoiceOptions?.Select(option => option.Label) ?? [])}).");
        Assert.Empty(liveEntries);
        var waiting = Save(live);
        var expected = await Finish(live, prompts, choice, liveEntries, first: 0);

        foreach (var (saved, fromChoice, first) in new[] { (stacked, false, 0), (waiting, true, 0), (waiting, true, 1) })
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            var restoredEntries = new List<ObjectRef>();
            using var replay = await GameFacade.FromSnapshot(saved, Position, facade =>
            {
                facade.SubscribePrompts(next => replayPrompts.Writer.TryWrite(next));
                RecordEntries(facade, restoredEntries);
            }).WaitAsync(HangGuard.Bound);
            var restored = await Next(replayPrompts);
            while (replayPrompts.Reader.TryRead(out var newer)) restored = newer;
            if (!fromChoice) restored = await AtReplacement(replay, replayPrompts, restored);
            Assert.Equal(choice.ModeOptions, restored.ModeOptions);
            Assert.Equal(choice.ChoiceOptions, restored.ChoiceOptions);
            var actual = await Finish(replay, replayPrompts, restored, restoredEntries, first);
            if (first == 0)
            {
                Assert.Equal(expected, actual);
                Assert.Equal(liveEntries, restoredEntries);
            }
            else
            {
                Assert.NotEqual(expected, actual);
                Assert.Equal(4, Boars(live.Bob).Count());
            }
        }
    }

    private static async Task<PromptDto> AtReplacement(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt)
    {
        while (prompt.ModeOptions is not { Count: 2 })
            prompt = await Answer(game, prompts, prompt, SnapshotReplayTests.NextCommand(game, prompt));
        return prompt;
    }

    private static async Task<string> Finish(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt,
        List<ObjectRef> entries, int first)
    {
        var order = prompt.ChoiceView is { } choice
            ? (GameCommand)new ChoiceCommand(choice.Kind, [prompt.ChoiceOptions![first].Id])
            : new ChooseModeCommand(first);
        prompt = await Answer(game, prompts, prompt, order);
        while (!game.LiveStack.IsEmpty)
            prompt = await Answer(game, prompts, prompt, new PassPriorityCommand());
        var expected = first == 0 ? 4 : 3;
        Assert.Equal(expected, Boars(game.Seats[1]).Count());
        Assert.Single(Boars(game.Seats[2]));
        Assert.Equal(expected + 1, entries.Count);
        return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }

    private static void RecordEntries(GameFacade game, List<ObjectRef> entries) =>
        game.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.ToZone == ZoneType.Battlefield && move.Card is Permanent { IsToken: true, Name: Boar } token)
                entries.Add(token.Ref);
        });

    private static GameSnapshot Save(GameFacade game) =>
        JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }

    private sealed class DeferredReplacementChoice : StubAgent, IPlayerAgent
    {
        internal TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<int> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<PriorityAction> ChoosePriorityActionAsync(GameContext ctx, CancellationToken ct) =>
            Task.FromResult(PriorityAction.Pass);

        public Task<int> ChooseReplacementOrderAsync(GameContext ctx, IReadOnlyList<string> options, CancellationToken ct)
        {
            Assert.Equal(2, options.Count);
            Asked.TrySetResult();
            return Answer.Task.WaitAsync(ct);
        }
    }
}
