using System.Text.Json;
using System.Threading.Channels;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Decisions;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

/// <summary>Undercity and the initiative's ventures (CR 727.2) through the facade at three seats: a
/// person's answers, a restored save at every question, a player who leaves and three bots.</summary>
public sealed class UndercityReplayTests
{
    private const int Seed = 5781;

    [Fact]
    public async Task ASaveAtEveryQuestionRestoresTheDungeonAndItsRoom()
    {
        using var game = Table();
        using var play = new Play(game);
        await play.Start();

        // Taking it and the upkeep both venture, in Alice's first upkeep (CR 603.3b).
        var ordering = await play.Until(p => p.TriggerOptions is not null);
        Assert.Equal(game.Alice.Id, ordering.PlayerId);
        Assert.Equal(["Venture into Undercity", "Venture into Undercity"], ordering.TriggerOptions!.Select(o => o.Text));
        using (var waiting = await Restore(game))
            Assert.Equal(ordering.TriggerOptions!.Select(o => o.Text),
                waiting.AliceAgent().PendingPayload!.TriggerOptions!.Select(o => o.Text));
        await play.Answer(ordering, new OrderTriggersCommand(
            ordering.TriggerOptions!.Select(o => o.TriggerId).ToArray()));

        var priority = await play.Until(IsPriority);
        var entries = Save(game).Log.Single(a => a.Command is OrderTriggersCommand).TriggerEntries!;
        Assert.Equal(["InitiativeTakenVenture", "InitiativeUpkeepVenture"], entries.Select(e => e.InherentKind).Order());
        Assert.All(entries, e => Assert.Null(e.ExactId));
        using (var stacked = await Restore(game))
            Assert.Equal(Stack(game), Stack(stacked));
        await play.Answer(priority, new PassPriorityCommand());

        var search = await play.Until(p => p.ExpectedKinds.Contains(nameof(ChooseLibraryPickCommand)));
        using (var asked = await Restore(game))
        {
            Assert.Equal(search.Candidates!.Count, asked.AliceAgent().PendingPayload!.Candidates!.Count);
            AssertSamePosition(game, asked);
        }
        await play.Answer(search, new ChooseLibraryPickCommand(search.Candidates![0].InstanceId));

        var room = await play.Until(p => p.ModeOptions is not null);
        Assert.Collection(room.ModeOptions!,
            o => Assert.StartsWith("Forge", o.Text),
            o => Assert.StartsWith("Lost Well", o.Text));
        using (var asked = await Restore(game))
            Assert.Equal(room.ModeOptions!.Select(o => o.Text),
                asked.AliceAgent().PendingPayload!.ModeOptions!.Select(o => o.Text));
        await play.Answer(room, new ChooseModeCommand(0));

        var target = await play.Until(p => p.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)));
        var bears = game.Alice.Zones.Battlefield.GetCards().Cast<Creature>().Single();
        using (var asked = await Restore(game)) AssertSamePosition(game, asked);
        await play.Answer(target, new ChooseTargetsCommand([bears.InstanceId]));

        var stackedForge = await play.Until(IsPriority);
        using (var stacked = await Restore(game))
        {
            Assert.Equal(Stack(game), Stack(stacked));
            AssertSamePosition(game, stacked);
        }
        await play.Answer(stackedForge, new PassPriorityCommand());
        await play.Until(p => IsPriority(p) && game.GetState().Stack.Count == 0);

        Assert.Equal(2, bears.Counters.Count(CounterType.PlusOnePlusOne));
        using var resolved = await Restore(game);
        AssertSamePosition(game, resolved);
        Assert.Equal(1, resolved.Alice.Venture.Current!.Room);
        Assert.Equal(2, resolved.Alice.Zones.Battlefield.GetCards().Cast<Creature>().Single()
            .Counters.Count(CounterType.PlusOnePlusOne));
    }

    [Fact]
    public async Task AHolderWhoConcedesWhileAskedWhichRoomPassesItInTheReplayToo()
    {
        using var game = Table();
        using var play = new Play(game);
        await play.Start();
        var room = await play.Until(p => p.ModeOptions is not null);
        Assert.Equal(game.Alice.Id, room.PlayerId);
        var moved = new List<VentureMarkerMovedEvent>();
        game.EventBus.Subscribe<VentureMarkerMovedEvent>(moved.Add);

        var departure = game.ConcedeAsync(game.Alice.Id);
        await play.Until(p => IsPriority(p) && game.GetState().Stack.Count == 0 && moved.Count > 0);
        await departure.WaitAsync(HangGuard.Bound);

        // CR 727.4 — the next player takes it and ventures; Alice's dungeon left with her.
        Assert.Same(game.Bob, game.Game.Initiative);
        Assert.Null(game.Alice.Venture.Current);
        Assert.Equal(game.Bob, Assert.Single(moved).Player);
        using var copy = await Restore(game);
        Assert.Equal(copy.Bob.Id, copy.Game.Initiative!.Id);
        Assert.Null(copy.Alice.Venture.Current);
        Assert.Equal((game.Bob.Venture.Current!.Definition.Name, 0),
            (copy.Bob.Venture.Current!.Definition.Name, copy.Bob.Venture.Current.Room));
    }

    /// <summary>CR 603.3b: a room ability ordered with another trigger of its owner keeps its place in a
    /// restored game.</summary>
    [Fact]
    public async Task ASavedOrderThatNamesARoomAbilityRestores()
    {
        using var game = TableWithAVentureWatcher();
        using var play = new Play(game);
        await play.Start();

        var ordering = await play.Until(p => p.TriggerOptions?.Any(o => o.Text.StartsWith("Search")) == true);
        await play.Answer(ordering, new OrderTriggersCommand(
            ordering.TriggerOptions!.Select(o => o.TriggerId).Reverse().ToArray()));
        var stacked = await play.Until(IsPriority);

        var saved = Save(game).Log.Last(a => a.Command is OrderTriggersCommand);
        Assert.Equal(2, saved.TriggerEntries!.Count);
        using (var restored = await GameFacade.FromSnapshot(Save(game), TableWithAVentureWatcher)
                   .WaitAsync(HangGuard.Bound))
        {
            Assert.Equal(Stack(game), Stack(restored));
            AssertSamePosition(game, restored);
        }
        await play.Answer(stacked, new PassPriorityCommand());
    }

    [Fact]
    public async Task ThreeBotsAnswerEveryQuestionOfTheDungeonLegally()
    {
        using var game = Table();
        foreach (var seat in game.Seats)
            game.ReplaceAgent(seat.Id, new BotPlayerAgent(seat,
                new BotConfig("Burn", RandomSeed: Seed, Strategy: "heuristic")));
        var moved = new List<VentureMarkerMovedEvent>();
        game.EventBus.Subscribe<VentureMarkerMovedEvent>(moved.Add);
        var completed = new TaskCompletionSource();
        game.EventBus.Subscribe<DungeonCompletedEvent>(_ => completed.TrySetResult());
        using var play = new Play(game);

        var running = play.Start();
        await completed.Task.WaitAsync(HangGuard.Bound);
        await game.ConcedeAsync(game.Alice.Id).WaitAsync(HangGuard.Bound);
        await game.ConcedeAsync(game.Bob.Id).WaitAsync(HangGuard.Bound);
        await running.WaitAsync(HangGuard.Bound);

        Assert.NotEmpty(moved);
        Assert.Equal(0, game.Game.Services.Decisions.FallbacksTaken);
        Assert.Equal(0, game.Game.Services.Decisions.IllegalAnswers(SeatKind.Bot));
    }

    private static bool IsPriority(PromptDto prompt) => prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand));

    private static GameFacade Table()
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Grizzly Bears"]), new Seat(), new Seat());
        table.Facade.Game.TakeInitiative(table.Alice);
        return table.Facade;
    }

    /// <summary>The table with a creature of Alice's that also triggers when her venture marker moves.</summary>
    private static GameFacade TableWithAVentureWatcher()
    {
        var game = Table();
        var bears = game.Alice.Zones.Battlefield.GetCards().Cast<Creature>().Single();
        var watcher = new TriggeredAbility(bears, game.Alice,
            new EventTriggerCondition<VentureMarkerMovedEvent>((e, _) => ReferenceEquals(e.Player, game.Alice)),
            effects: [new Effect("Gain 1 life", context =>
            {
                Fx.GainLife(context.Controller, 1);
                return ValueTask.CompletedTask;
            })]);
        bears.AddAbility(watcher);
        game.Triggers.RegisterTriggeredAbility(watcher);
        return game;
    }

    private static async Task<GameFacade> Restore(GameFacade game) =>
        await GameFacade.FromSnapshot(Save(game), Table).WaitAsync(HangGuard.Bound);

    private static GameSnapshot Save(GameFacade game) =>
        JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;

    private static IEnumerable<string?> Stack(GameFacade game) => game.GetState().Stack.Select(o => o.Description);

    private static void AssertSamePosition(GameFacade expected, GameFacade actual)
    {
        static string Of(GameFacade game) => System.Text.RegularExpressions.Regex.Replace(
                StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount), "#[a-f0-9]{6}", "")
            + string.Join(";", game.Seats.Select(s =>
                $"{s.Venture.Current?.Definition.Name} {s.Venture.Current?.Room} [{string.Join(",", s.Venture.Completed)}]"));
        Assert.Equal(Of(expected), Of(actual));
    }

    private sealed class Play : IDisposable
    {
        private readonly GameFacade _game;
        private readonly Channel<PromptDto> _prompts = Channel.CreateUnbounded<PromptDto>();
        private readonly IDisposable _subscription;

        internal Play(GameFacade game)
        {
            _game = game;
            _subscription = game.SubscribePrompts(p => _prompts.Writer.TryWrite(p));
        }

        internal Task Start() =>
            _game.StartFullGameAsync(firstPlayerSlot: 0, rng: new GameRandom(Seed)).WaitAsync(HangGuard.Bound);

        internal Task Answer(PromptDto prompt, GameCommand command) =>
            _game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);

        /// <summary>Keep every hand and pass until a prompt <paramref name="stop"/> accepts.</summary>
        internal async Task<PromptDto> Until(Func<PromptDto, bool> stop)
        {
            while (true)
            {
                var prompt = await _prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
                if (stop(prompt)) return prompt;
                GameCommand command = prompt.ExpectedKinds[0] switch
                {
                    nameof(MulliganCommand) => new MulliganCommand(true),
                    nameof(DeclareAttackersCommand) => new DeclareAttackersCommand([]),
                    nameof(DeclareBlockersCommand) => new DeclareBlockersCommand([]),
                    _ when prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)) => new PassPriorityCommand(),
                    _ when prompt.ExpectedKinds.Contains(nameof(ChooseLibraryPickCommand)) =>
                        new ChooseLibraryPickCommand(prompt.Candidates![0].InstanceId),
                    nameof(OrderTriggersCommand) => new OrderTriggersCommand(
                        prompt.TriggerOptions!.Select(o => o.TriggerId).ToArray()),
                    _ => throw new InvalidOperationException(string.Join(", ", prompt.ExpectedKinds)),
                };
                await Answer(prompt, command);
            }
        }

        public void Dispose() => _subscription.Dispose();
    }
}
