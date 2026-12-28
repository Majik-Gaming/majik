using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class DeathTokenBatchReplayTests
{
    private const int Seed = 4227;
    private const string Tribble = DeathTokenBatchReleasedCardsInAGameTests.Tribble;
    private const string Emulator = DeathTokenBatchReleasedCardsInAGameTests.Emulator;

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ACopyOfAStolenSourcesDeathKeepsItsIncarnationAndOwnController(int seats)
    {
        using var game = DeathTokenBatchReleasedCardsInAGameTests.Table(seats);
        var source = ScenarioKit.Steal(game, game.Alice, game.Bob, Tribble);
        var departed = source.Ref;
        using (game.Game.EnterScope()) source.Counters.Add(CounterType.PlusOnePlusOne, 3);
        DiesDrawProof.Kill(game, source);
        var stack = game.Services.Stack;
        TriggeredAbility copy;
        using (game.Game.EnterScope())
        {
            game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
            var original = Assert.Single(stack.TargetableEntries().OfType<StackEntry>());
            Assert.Same(game.Bob, Assert.IsType<TriggeredAbility>(original.Object).Controller);
            game.Services.Zones.MoveCard(source, ZoneType.Graveyard, ZoneType.Battlefield, game.Alice);
            copy = Assert.IsType<TriggeredAbility>(OntoTheStack.TryCopyTrigger(stack, original, game.Alice, game.Services.EventBus));
        }
        Assert.Equal(departed, copy.SourceObject);
        Assert.NotEqual(departed, source.Ref);
        var fork = SandboxGame.From(game.Players, new GameRandom(Seed), _ => new ScriptedAgent { PlainAnswers = true },
            stack, game.Services.TurnState, game.Services.Cards);
        Assert.True(fork.State.IsComplete);
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync().WaitAsync(HangGuard.Bound);
        Assert.Equal(4, Tokens(fork.Game.Players[0]).Length);
        Assert.Equal(4, Tokens(fork.Game.Players[1]).Length);
        Assert.Empty(Tokens(game.Alice));
        Assert.Empty(Tokens(game.Bob));

        if (seats == 4) game.Game.Leave(game.Bob, LeaveReason.Conceded);
        await game.ResolveAsync();
        Assert.Equal(4, Tokens(game.Alice).Length);
        Assert.Equal(seats == 2 ? 4 : 0, Tokens(game.Bob).Length);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SaveAtTheOrderPromptAndReplayEitherOrder(int seats)
    {
        using var live = Position(seats);
        var source = live.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Single(card => card.Name == Tribble);
        var fallout = live.Bob.Zones.Hand.CardsView.Single(card => card.Name == "Volcanic Fallout");
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var prompt = await Next(prompts);
        while (!prompt.ExpectedKinds.Contains(nameof(OrderTriggersCommand)))
        {
            var cast = live.CurrentPhase == StepStateType.BeginningOfCombat && source.Counters.Count(CounterType.PlusOnePlusOne) == 1
                && prompt.LegalActions?.CastableCardIds.Contains(fallout.InstanceId) == true;
            var command = cast ? LiveTable.Cast(fallout)
                : prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : SnapshotReplayTests.NextCommand(live, prompt);
            prompt = await Answer(live, prompts, prompt, command);
        }

        var original = Fingerprint(live);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var originalOrder = prompt.TriggerOptions!.Select(option => option.TriggerId).ToArray();
        Assert.Equal(2, originalOrder.Length);
        if (seats == 4)
        {
            using var departure = await GameFacade.FromSnapshot(snapshot, () => Position(seats)).WaitAsync(HangGuard.Bound);
            await departure.ConcedeAsync(departure.Alice.Id).WaitAsync(HangGuard.Bound);
            Assert.True(departure.Alice.HasLost);
            Assert.Empty(departure.Seats.SelectMany(Tokens));
        }
        var forward = await RunBranch(reverse: false);
        var reverse = await RunBranch(reverse: true);
        Assert.Equal(forward.Names.Reverse(), reverse.Names);
        Assert.Equal(original, Fingerprint(live));
        var resolved = await Finish(live, prompts, prompt, originalOrder);
        Assert.Equal(forward.Fingerprint, resolved.Fingerprint);
        Assert.Equal(forward.Names, resolved.Names);

        async Task<(string Fingerprint, string[] Names)> RunBranch(bool reverse)
        {
            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(snapshot, () => Position(seats),
                facade => facade.SubscribePrompts(next => replayPrompts.Writer.TryWrite(next))).WaitAsync(HangGuard.Bound);
            var restored = await Next(replayPrompts);
            while (replayPrompts.Reader.TryRead(out var later)) restored = later;
            Assert.Equal(prompt.ExpectedKinds, restored.ExpectedKinds);
            Assert.Equal(prompt.PlayerId, restored.PlayerId);
            var order = restored.TriggerOptions!.Select(option => option.TriggerId).ToArray();
            Assert.Equal(originalOrder, order);
            return await Finish(replay, replayPrompts, restored, reverse ? order.Reverse().ToArray() : order);
        }
    }

    private static async Task<(string Fingerprint, string[] Names)> Finish(GameFacade game, Channel<PromptDto> prompts,
        PromptDto prompt, Guid[] order)
    {
        var names = new List<string>();
        game.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move is { ToZone: ZoneType.Battlefield, Card: Permanent { IsToken: true } token }) names.Add(token.Name);
        });
        prompt = await Answer(game, prompts, prompt, new OrderTriggersCommand(order));
        while (game.LiveStack.Count > 0)
            prompt = await Answer(game, prompts, prompt, SnapshotReplayTests.NextCommand(game, prompt));
        Assert.Equal(2, names.Count(name => name == "Tribble Token"));
        Assert.Equal(2, names.Count(name => name == "Borg Token"));
        return (Fingerprint(game), [.. names]);
    }

    private static GameFacade Position(int seats)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var alice = new Seat(Battlefield: [Tribble, Emulator]);
        var bob = new Seat(Hand: ["Volcanic Fallout"], Battlefield: ["Mountain", "Mountain", "Mountain"]);
        return (seats == 2 ? LiveTable.Create(alice, bob) : LiveTable.Create(alice, bob, new Seat(), new Seat())).Facade;
    }

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);

    private static Permanent[] Tokens(Player player) =>
        [.. player.Zones.Battlefield.CardsView.OfType<Permanent>().Where(permanent => permanent.IsToken)];

    private static Task<PromptDto> Next(Channel<PromptDto> channel) =>
        channel.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> channel, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(channel);
    }
}
