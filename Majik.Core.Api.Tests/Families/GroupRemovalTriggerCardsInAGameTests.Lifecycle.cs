using System.Text.Json;
using System.Threading.Channels;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class GroupRemovalTriggerCardsInAGameTests
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task BothBotsHoldAnEntrySweepWhenTheirOwnLossWouldBeWorse(int seats, bool clientBot)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var theirs = game.Players[^1];
        game.SetTurn(you);
        var sweeper = game.Place(you, Enterprise, ZoneType.Hand);
        var own = Put(game, you, "Scaled Wurm", tapped: true);
        var enemy = Put(game, game.Bob, "Grizzly Bears", tapped: true);
        var bigger = Put(game, theirs, "Scaled Wurm");
        for (var i = 0; i < 5; i++) Put(game, you, "Plains");

        IPlayerAgent bot = clientBot ? BotSeat.Create(you, "Midrange", seed: 1) : new HeuristicBotAgent();
        Assert.IsNotType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));

        bigger.Tap(); // The small opposing loss did not justify losing the Wurm. Both losses do.
        var action = Assert.IsType<PriorityAction.CastSpell>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(sweeper, action.Card);
        Assert.True(await game.ActAsync(you, action));
        await game.ResolveAsync();
        Assert.All(new[] { own, enemy, bigger }, card => Assert.Equal(ZoneType.Graveyard, card.Zone));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AWaitingWipeUsesTheForksBoard(int seats)
    {
        using var game = Table(seats);
        var victim = Put(game, game.Bob, "Grizzly Bears", tapped: true);
        var source = await game.EnterAsync(game.Alice, Enterprise);
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        var parent = StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
        var fork = SandboxGame.From(game.Players, new GameRandom(735),
            _ => new ScriptedAgent { PlainAnswers = true }, game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        using (fork.Driver.Open())
        {
            Assert.Empty(fork.State.StackCopyIssues);
            var theirCopy = (Permanent)fork.State.CardMap[victim.InstanceId];
            theirCopy.Untap();
            fork.Game.Services.Zones.MoveCardTo(fork.State.CardMap[source.InstanceId], ZoneType.Exile);
            await fork.Driver.PriorityRoundAsync();
            Assert.True(theirCopy.IsPresentOnBattlefield);
        }

        Assert.Equal(parent, StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Graveyard, victim.Zone);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AStackCopyResolvesAfterItsSourceLeavesAndTheOriginalFindsAnEmptyGroup(int seats)
    {
        using var game = Table(seats);
        var you = game.Alice;
        var victim = Put(game, game.Bob, "Tolarian Terror", tapped: true);
        var source = await game.EnterAsync(you, "Sunblast Angel");
        game.Services.Triggers.PutPendingTriggersOnStack(you);
        var original = Assert.IsType<StackEntry>(Assert.Single(game.Services.Stack.TargetableEntries()));
        var copy = OntoTheStack.CopyTriggeredMode(game.Services.Stack, original, you, game.Services.EventBus);
        Assert.Same(copy, game.Services.Stack.Top);
        game.Leave(source, ZoneType.Exile);

        var moves = game.Record<CardMovedEvent>();
        await SelfCyclingInAGameTests.ResolveNext(game, you);
        Assert.Equal(ZoneType.Graveyard, victim.Zone);
        Assert.Single(game.Services.Stack.GetAll());
        await game.ResolveAsync();
        Assert.Single(moves, move => ReferenceEquals(move.Card, victim));
    }

    [Theory]
    [InlineData(2, 0, ZoneType.Exile)]
    [InlineData(4, 1, ZoneType.Hand)]
    public async Task AReplacementChoiceChangesOnlyItsCreature(int seats, int order, ZoneType destination)
    {
        using var game = Table(seats);
        var foe = game.Players[^1];
        var redirected = Put(game, foe, "Grizzly Bears", tapped: true);
        var dies = Put(game, game.Bob, "Runeclaw Bear", tapped: true);
        foreach (var zone in new[] { ZoneType.Exile, ZoneType.Hand })
            game.Services.Replacements.Register(new LambdaReplacement<ZoneMoveIntent>(
                (move, _) => ReferenceEquals(move.Card, redirected) && move.ToZone == ZoneType.Graveyard,
                (move, _) => move with { ToZone = zone }, tag: "Sweep victim to " + zone));
        game.Script(foe).QueueReplacementOrder(order);

        await game.EnterAsync(game.Alice, Enterprise);
        await game.ResolveAsync();

        Assert.Single(game.Script(foe).ReplacementOrdersAsked);
        Assert.Equal(destination, redirected.Zone);
        Assert.Equal(ZoneType.Graveyard, dies.Zone);
    }

    [Fact]
    public async Task ADepartingControllerLosesThePendingWipe()
    {
        using var game = Table(4);
        var creature = Put(game, game.Bob, "Grizzly Bears", tapped: true);
        await game.EnterAsync(game.Alice, Enterprise);
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        Assert.Single(game.Services.Stack.GetAll());

        game.Game.Leave(game.Alice, LeaveReason.Conceded);
        await game.ResolveAsync();

        Assert.True(creature.IsPresentOnBattlefield);
        Assert.Empty(game.Services.Stack.GetAll());
    }

    [Fact]
    public async Task AReturningSagasOwnerCanConcedeDuringReadAhead()
    {
        using var game = Table(4);
        var saga = Put(game, game.Bob, "The Elder Dragon War");
        saga.ChangeController(game.Alice);
        var land = Put(game, game.Alice, "Forest");
        var dragon = await game.EnterAsync(game.Alice, "Worldgorger Dragon");
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, saga.Zone);
        Assert.Equal(ZoneType.Exile, land.Zone);
        var choice = new WaitingReadAhead();
        game.SetAgent(game.Bob, choice);

        game.Leave(dragon, ZoneType.Graveyard);
        var resolution = game.ResolveAsync();
        Task? concession = null;
        try
        {
            Assert.Same(choice.Asked.Task, await Task.WhenAny(resolution, choice.Asked.Task).WaitAsync(HangGuard.Bound));
            concession = game.Game.ConcedeWhenNextChecked(game.Bob);
        }
        finally
        {
            choice.Answer.TrySetResult(1);
        }

        await resolution.WaitAsync(HangGuard.Bound);
        await concession!.WaitAsync(HangGuard.Bound);
        Assert.True(game.Bob.HasLost);
        Assert.False(saga.IsPresentOnBattlefield);
        Assert.True(land.IsPresentOnBattlefield);
    }

    private sealed class WaitingReadAhead : StubAgent, IPlayerAgent
    {
        internal TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<int> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<PriorityAction> ChoosePriorityActionAsync(GameContext ctx, CancellationToken ct) =>
            Task.FromResult(PriorityAction.Pass);

        public Task<int> ChooseModeAsync(GameContext ctx, IReadOnlyList<string> modes, IReadOnlyList<BotIntent>? intents,
            CancellationToken ct)
        {
            Assert.Equal(3, modes.Count);
            Asked.TrySetResult();
            return Answer.Task.WaitAsync(ct);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheWaitingWipeReplaysToIdenticalMovesAndFingerprint(int seats)
    {
        const int seed = 8104;
        using var live = Position();
        using var cancel = new CancellationTokenSource();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(value => prompts.Writer.TryWrite(value));
        var moves = Observe(live);
        try
        {
            await live.StartFullGameAsync(maxTurns: 1, rng: new GameRandom(seed), firstPlayerSlot: 0, ct: cancel.Token);
            var prompt = await Next(prompts.Reader);
            for (var i = 0; live.LiveStack.Top is not TriggeredAbility { DefinedEffect: EffectDef.Destroy }; i++)
            {
                Assert.True(i < 100, "the entry trigger becomes the top stack object in the first main phase");
                var ship = live.Alice.Zones.Hand.CardsView.FirstOrDefault(card => card.Name == Enterprise);
                GameCommand command = prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                    : ship is not null && prompt.LegalActions?.CastableCardIds.Contains(ship.InstanceId) == true
                        ? LiveTable.Cast(ship) : SnapshotReplayTests.NextCommand(live, prompt);
                await Answer(live, prompt, command);
                prompt = await Next(prompts.Reader);
            }

            var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
            var fingerprint = await Finish(live, prompts.Reader, prompt);
            Assert.Single(moves);

            var restoredPrompts = Channel.CreateUnbounded<PromptDto>();
            List<string> restoredMoves = [];
            using var restored = await GameFacade.FromSnapshot(snapshot, Position, game =>
            {
                restoredMoves = Observe(game);
                game.SubscribePrompts(value => restoredPrompts.Writer.TryWrite(value));
            }, cancel.Token).WaitAsync(HangGuard.Bound);
            Assert.IsType<TriggeredAbility>(restored.LiveStack.Top);
            var restoredPrompt = await Next(restoredPrompts.Reader);
            while (restoredPrompts.Reader.TryRead(out var queued)) restoredPrompt = queued;
            Assert.Equal(fingerprint, await Finish(restored, restoredPrompts.Reader, restoredPrompt));
            Assert.Equal(moves, restoredMoves);
        }
        finally
        {
            await cancel.CancelAsync();
        }

        GameFacade Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var alice = new Seat(Hand: [Enterprise], Battlefield: [.. Enumerable.Repeat("Plains", 5)]);
            var bob = new Seat(Battlefield: ["Grizzly Bears"]);
            var table = seats == 2 ? LiveTable.Create(alice, bob) : LiveTable.Create(alice, bob, new Seat(), new Seat());
            ((Permanent)Assert.Single(table.Bob.Zones.Battlefield.CardsView)).Tap();
            return table.Facade;
        }

        static List<string> Observe(GameFacade game)
        {
            List<string> moves = [];
            game.EventBus.Subscribe<CardMovedEvent>(move =>
            {
                if (move is { FromZone: ZoneType.Battlefield, ToZone: ZoneType.Graveyard })
                    moves.Add($"{move.Card.InstanceId} {move.ToZone}");
            });
            return moves;
        }

        static Task<PromptDto> Next(ChannelReader<PromptDto> reader) => reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static Task Answer(GameFacade game, PromptDto prompt, GameCommand command) =>
            game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);

        static async Task<string> Finish(GameFacade game, ChannelReader<PromptDto> reader, PromptDto prompt)
        {
            while (game.LiveStack.Count > 0)
            {
                await Answer(game, prompt, new PassPriorityCommand());
                prompt = await Next(reader);
            }
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
        }
    }
}
