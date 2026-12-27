using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Rules;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class ShuffleRedrawInAGameTests
{
    [Fact]
    public async Task CommanderReplacementAndOtherCardsShareTheMove()
    {
        var seat = new TestSeat(Commanders: ["Isamaru, Hound of Konda"], Deck: ScenarioKit.Library);
        using var game = new TestGame(alice: seat, bob: seat, carol: seat, dave: seat, format: GameFormat.Commander);
        var commander = Assert.Single(game.CommandersOf(game.Bob));
        game.Place(game.Bob, commander, ZoneType.Graveyard);
        var held = game.Place(game.Bob, "Plains", ZoneType.Hand);
        game.Script(game.Bob).QueueYesNo(true);
        var batches = game.Record<CardsMovedTogetherEvent>();

        await ScenarioKit.Cast(game, game.Alice, Echo, "4UU");
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Command, commander.Zone);
        var batch = Assert.Single(batches, e => e.Moves.Moves.Any(m => m.Card == held));
        Assert.Contains(batch.Moves.Moves, m => m.Card == held && m.ToZone == ZoneType.Library);
        Assert.Contains(batch.Moves.Moves, m => m.Card == commander && m.ToZone == ZoneType.Command);
    }

    [Fact]
    public async Task SeededForksKeepTheWheelAndLeaveTheParentUntouched()
    {
        using var live = NewTable(4);
        foreach (var player in live.Players)
            foreach (var name in ScenarioKit.Library) live.Place(player, name, ZoneType.Library);
        var wheel = await ScenarioKit.Cast(live, live.Alice, Echo, "4UU");
        var before = StateFingerprint.Of(live.Players, live.Services.Stack, live.Services.Triggers.PendingCount);

        var first = await Fork();
        var second = await Fork();
        Assert.Equal(28, first.Length);
        Assert.Equal(first, second);
        Assert.Equal(ZoneType.Stack, wheel.Zone);
        Assert.Equal(before, StateFingerprint.Of(live.Players, live.Services.Stack, live.Services.Triggers.PendingCount));

        async Task<Guid[]> Fork()
        {
            var fork = SandboxGame.From(live.Players, new GameRandom(7191), _ => new ScriptedAgent { PlainAnswers = true },
                live.Services.Stack, live.Services.TurnState, live.Services.Cards);
            using var scope = fork.Driver.Open();
            var draws = new List<Guid>();
            fork.Game.Services.EventBus.Subscribe<CardDrawnEvent>(e => draws.Add(e.Card.InstanceId));
            Assert.Empty(fork.State.StackCopyIssues);
            await fork.Driver.PriorityRoundAsync();
            return [.. draws];
        }
    }

    [Fact]
    public async Task SavedSpellReplaysTheShufflesAndDraws()
    {
        const int seed = 350972802;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var wheel = Assert.Single(live.Alice.Zones.Hand.CardsView, card => card.Name == Echo);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(seed));
        var prompt = await Next(prompts);
        while (!(live.LiveStack.Count == 1 && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))))
        {
            var command = prompt.PlayerId == live.Alice.Id
                && prompt.LegalActions?.CastableCardIds.Contains(wheel.InstanceId) == true
                ? LiveTable.Cast(wheel)
                : prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))
                    ? new ChooseManaCommand([]) : SnapshotReplayTests.NextCommand(live, prompt);
            prompt = await Answer(live, prompts, prompt, command);
        }

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            game => game.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var newer)) restored = newer;
        Assert.Equal(prompt.PlayerId, restored.PlayerId);
        Assert.Equal(prompt.ExpectedKinds, restored.ExpectedKinds);
        Assert.Equal(Fingerprint(live), Fingerprint(replay));

        var original = await Finish(live, prompts, prompt);
        var replayed = await Finish(replay, replayPrompts, restored);
        Assert.Equal(original.State, replayed.State);
        Assert.Equal(original.Trace, replayed.Trace);
        Assert.Equal(original.State, Fingerprint(live));

        static GameFacade Position() => LiveTable.Create(
            new Seat(Hand: [Echo], Battlefield: [.. Enumerable.Repeat("Island", 6)], Wastes: 20),
            new Seat(Graveyard: ["Plains"]), new Seat(), new Seat()).Facade;

        static string Fingerprint(GameFacade game) =>
            StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);

        static Task<PromptDto> Next(Channel<PromptDto> queue) =>
            queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> queue, PromptDto current, GameCommand command)
        {
            await game.SubmitAsync(command with { PlayerId = current.PlayerId }).WaitAsync(HangGuard.Bound);
            return await Next(queue);
        }

        static async Task<(string State, string[] Trace)> Finish(GameFacade game, Channel<PromptDto> queue, PromptDto current)
        {
            var trace = new List<string>();
            game.EventBus.Subscribe<LibraryShuffledEvent>(e => trace.Add($"shuffle:{e.Player.Id}:{e.CardCount}"));
            game.EventBus.Subscribe<CardDrawnEvent>(e => trace.Add($"draw:{e.Player.Id}:{e.Card.InstanceId}"));
            while (game.LiveStack.Count > 0) current = await Answer(game, queue, current, new PassPriorityCommand());
            Assert.Equal(32, trace.Count);
            return (Fingerprint(game), [.. trace]);
        }
    }
}
