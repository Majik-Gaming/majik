using System.Text.Json;
using System.Threading.Channels;
using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

public sealed class MonarchReplayTests
{
    private const int Seed = 736;
    private const string Draw = "Monarch — Draw a card";
    private const string Bears = "Monarch — The controller of Grizzly Bears becomes the monarch";
    private const string Giant = "Monarch — The controller of Hill Giant becomes the monarch";
    private const string Hidden = "Monarch — The face-down creature’s controller becomes the monarch";
    private const string CardTrigger = "The observer saw the hit";

    [Fact]
    public async Task SplitDamageReplaysFromTheTriggerAndFromAfterTheResponse()
    {
        using var original = SplitTable();
        using var play = new TablePlay(original);
        var hits = new List<int>();
        original.EventBus.Subscribe<CombatDamageDealtEvent>(hit => hits.Add(hit.Amount));
        await play.Start();
        var first = await play.Until(p => AtDamagePriority(original, p));
        Assert.Equal([1], hits);
        Assert.Equal(2, original.GetState().Stack.Count);
        AssertMonarchForEveryViewer(original, original.Bob.Id);

        var stacked = Save(original);
        using var fromStack = await GameFacade.FromSnapshot(stacked, SplitTable).WaitAsync(HangGuard.Bound);
        AssertSameWindow(original, first, fromStack);
        using var stackPlay = new TablePlay(fromStack);
        await Respond(play, original);
        await Respond(stackPlay, fromStack);

        var after = await play.Until(p => AtDamagePriority(original, p) && original.LiveStack.Count == 0);
        await stackPlay.Until(p => AtDamagePriority(fromStack, p) && fromStack.LiveStack.Count == 0);
        Assert.Equal([1], hits);
        AssertMonarchForEveryViewer(original, original.Alice.Id);
        Assert.Equal(Position(original), Position(fromStack));

        using var fromResponse = await GameFacade.FromSnapshot(Save(original), SplitTable).WaitAsync(HangGuard.Bound);
        AssertSameWindow(original, after, fromResponse);
        using var responsePlay = new TablePlay(fromResponse);
        var remaining = new List<int>();
        fromResponse.EventBus.Subscribe<CombatDamageDealtEvent>(hit => remaining.Add(hit.Amount));

        await play.Answer(after, new PassPriorityCommand());
        await stackPlay.Answer(fromStack.Alice.Id, new PassPriorityCommand());
        await responsePlay.Answer(fromResponse.Alice.Id, new PassPriorityCommand());
        await play.Until(_ => original.CurrentPhase == StepStateType.PostCombatMain);
        await stackPlay.Until(_ => fromStack.CurrentPhase == StepStateType.PostCombatMain);
        await responsePlay.Until(_ => fromResponse.CurrentPhase == StepStateType.PostCombatMain);

        Assert.Equal([1, 5], hits);
        Assert.Equal([5], remaining);
        Assert.Equal(Position(original), Position(fromStack));
        Assert.Equal(Position(original), Position(fromResponse));
        AssertMonarchForEveryViewer(fromResponse, fromResponse.Alice.Id);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            GameFacade.FromSnapshot(stacked with { EngineBuildId = "different-build" }, SplitTable));

        static bool AtDamagePriority(GameFacade game, PromptDto prompt) =>
            game.CurrentPhase == StepStateType.CombatDamage && prompt.LegalActions is not null;

        static void AssertSameWindow(GameFacade live, PromptDto prompt, GameFacade restored)
        {
            Assert.Equal(live.CurrentPhase, restored.CurrentPhase);
            var restoredPrompt = restored.AliceAgent().PendingPayload!;
            Assert.Equal(prompt.ExpectedKinds, restored.AliceAgent().ExpectedCommandKinds!.Select(kind => kind.Name));
            Assert.Equal(prompt.LegalActions!.CastableCardIds.Count, restoredPrompt.LegalActions!.CastableCardIds.Count);
            Assert.Equal(live.Seats.Select(s => s.ManaPool.Total), restored.Seats.Select(s => s.ManaPool.Total));
            Assert.Equal(live.GetState().Stack.Select(o => o.Description), restored.GetState().Stack.Select(o => o.Description));
            AssertMonarchForEveryViewer(restored, live.Game.Monarch == live.Alice ? restored.Alice.Id : restored.Bob.Id);
            Assert.Equal(Position(live), Position(restored));
        }

        static Task Respond(TablePlay table, GameFacade game) =>
            table.Answer(game.Alice.Id, LiveTable.Cast(game.Alice.Zones.Hand.GetCards().Single(c => c.Name == "Giant Growth")));
    }

    private static GameFacade SplitTable()
    {
        var table = LiveTable.Create(new Seat(Hand: ["Giant Growth"], Battlefield: ["Fencing Ace", "Forest"]),
            new Seat(), new Seat());
        var ace = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Fencing Ace");
        CombatDamagePriorityInAGameTests.RegisterHitTrigger(table.Facade, ace);
        table.Facade.Game.BecomeMonarch(table.Bob);
        return table.Facade;
    }

    [Fact]
    public async Task CombatOrderReplaysBothHitsAndACardTriggerWithFreshIds()
    {
        using var original = CombatTable();
        using var play = new TablePlay(original);
        await play.Start();
        var ordering = await play.Until(p => p.TriggerOptions is not null);
        var proposed = ordering.TriggerOptions!;
        Assert.Equal(original.Bob.Id, ordering.PlayerId);
        Assert.Equal(3, proposed.Count);
        Assert.All(proposed.Where(o => o.Text != CardTrigger), o => Assert.Null(o.SourceInstanceId));
        Assert.NotNull(proposed.Single(o => o.Text == CardTrigger).SourceInstanceId);
        AssertMonarchForEveryViewer(original, original.Bob.Id);

        var waiting = Save(original);
        using var waitingCopy = await GameFacade.FromSnapshot(waiting, () => CombatTable(shiftFiringIds: true)).WaitAsync(HangGuard.Bound);
        var recovered = waitingCopy.BobAgent().PendingPayload!.TriggerOptions!;
        Assert.Equal(proposed.Select(o => o.Text), recovered.Select(o => o.Text));
        Assert.Empty(proposed.Select(o => o.TriggerId).Intersect(recovered.Select(o => o.TriggerId)));
        AssertMonarchForEveryViewer(waitingCopy, waitingCopy.Bob.Id);

        string[] pushOrder = [Giant, CardTrigger, Bears];
        await play.Answer(ordering, new OrderTriggersCommand(
            pushOrder.Select(text => proposed.Single(o => o.Text == text).TriggerId).ToArray()));
        var priority = await play.Until(p => p.ExpectedKinds.Contains(nameof(PassPriorityCommand)));
        var stack = AssertCombatStack(original);
        Assert.Equal(pushOrder, stack.Select(o => o.Description == "Combat observer trigger" ? CardTrigger : o.Description));
        var stacked = Save(original);
        var accepted = stacked.Log.Single(a => a.Command is OrderTriggersCommand).TriggerEntries!;
        var giant = accepted[0];
        var bears = accepted[2];
        Assert.Equal("MonarchCombatDamageTransfer", giant.InherentKind);
        Assert.Equal(1, giant.ControllerSeat);
        Assert.Equal(giant.InherentKind, bears.InherentKind);
        Assert.Equal(giant.ControllerSeat, bears.ControllerSeat);
        Assert.NotNull(giant.Source);
        Assert.NotNull(bears.Source);
        Assert.NotEqual(giant.Source, bears.Source);
        Assert.NotNull(giant.Incarnation);
        Assert.NotNull(bears.Incarnation);
        Assert.All(new[] { giant, bears }, entry => Assert.Null(entry.ExactId));

        using var stackCopy = await GameFacade.FromSnapshot(stacked, () => CombatTable(shiftFiringIds: true)).WaitAsync(HangGuard.Bound);
        Assert.Equal(stack.Select(o => o.Description), AssertCombatStack(stackCopy).Select(o => o.Description));
        AssertMonarchForEveryViewer(stackCopy, stackCopy.Bob.Id);
        Assert.Equal(Position(original), Position(stackCopy));

        await play.Answer(priority, new PassPriorityCommand());
        await play.Until(p => p.ExpectedKinds.Contains(nameof(PassPriorityCommand))
            && original.GetState().Stack.Count == 0);
        AssertMonarchForEveryViewer(original, original.Alice.Id);
        using var resolved = await GameFacade.FromSnapshot(Save(original), () => CombatTable(shiftFiringIds: true)).WaitAsync(HangGuard.Bound);
        AssertMonarchForEveryViewer(resolved, resolved.Alice.Id);
        Assert.Equal(Position(original), Position(resolved));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EndStepOrderLabelsAndSavesTheSourceFreeDraw(bool legacyExactId)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var game = DrawTable();
        using var play = new TablePlay(game);
        await play.Start();
        var prompt = await play.Until(p => p.TriggerOptions is not null);
        var draw = Assert.Single(prompt.TriggerOptions!, o => o.SourceInstanceId is null);
        Assert.Equal(Draw, draw.Text);
        await play.Answer(prompt, new OrderTriggersCommand(prompt.TriggerOptions!.Select(o => o.TriggerId).ToArray()));
        await play.Until(p => p.ExpectedKinds.Contains(nameof(PassPriorityCommand)));
        var stackDraw = Assert.Single(game.GetState().Stack, o => o.Description == Draw);
        Assert.Null(stackDraw.SourceCardId);
        Assert.Equal(game.Alice.Id, stackDraw.ControllerId);
        var saved = Save(game);
        var binding = Assert.Single(saved.Log.Single(a => a.Command is OrderTriggersCommand).TriggerEntries!,
            entry => entry.InherentKind == "MonarchEndStepDraw");
        Assert.Null(binding.Source);
        Assert.Null(binding.Incarnation);
        Assert.Null(binding.ExactId);
        Assert.Equal(0, binding.ControllerSeat);

        var recovery = legacyExactId
            ? GameFacade.Rehydrate(DrawTable, Seed, ReplaceWithLegacyDrawBinding(saved), saved.EngineBuildId)
            : GameFacade.FromSnapshot(saved, DrawTable);
        using var copy = await recovery.WaitAsync(HangGuard.Bound);
        Assert.Contains(copy.GetState().Stack, o => o.Description == Draw && o.ControllerId == copy.Alice.Id);
        Assert.Equal(Position(game), Position(copy));
    }

    private static IReadOnlyList<LoggedCommand> ReplaceWithLegacyDrawBinding(GameSnapshot saved) =>
        saved.Log.Select(action => action.Command is OrderTriggersCommand order
            ? action with
            {
                TriggerEntries = action.TriggerEntries!.Select((entry, i) => entry.InherentKind is null
                    ? entry
                    : new ReplayTriggerEntry(null, null, null, 0, order.StackObjectIdsInOrder[i])).ToArray(),
            }
            : action).ToArray();

    [Fact]
    public async Task HiddenAttackerUsesAPublicLabelAndBotOrdersTheWholeBatch()
    {
        using var game = CombatTable(faceDown: true);
        game.ReplaceAgent(game.Bob.Id, new BotPlayerAgent(game.Bob,
            new BotConfig("Burn", RandomSeed: Seed, Strategy: "heuristic")));
        using var play = new TablePlay(game);
        await play.Start();
        await play.Until(p => game.GetState().Stack.Count == 3);

        foreach (var seat in game.Seats)
        {
            var stack = game.GetStateFor(seat.Id)!.Stack;
            Assert.Equal(3, stack.Count);
            Assert.All(stack, o => Assert.Equal(game.Bob.Id, o.ControllerId));
            var hidden = Assert.Single(stack, o => o.Description == Hidden);
            Assert.Null(hidden.SourceCardId);
            Assert.Contains(stack, o => o.Description == Bears);
            Assert.DoesNotContain(stack, o => o.Description.Contains("Hill Giant", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task DepartingHolderRefreshesAnotherSeatsPromptAndReplaysSuccession()
    {
        using var game = SuccessionTable();
        using var play = new TablePlay(game);
        await play.Start();
        var priority = await play.Until(p => p.ExpectedKinds.Contains(nameof(PassPriorityCommand)));
        Assert.Equal(game.Alice.Id, priority.PlayerId);
        var changes = new List<MonarchChangedEvent>();
        game.EventBus.Subscribe<MonarchChangedEvent>(changes.Add);
        var departure = game.ConcedeAsync(game.Seats[2].Id);
        var refreshed = await play.Next();
        Assert.Equal(priority.PlayerId, refreshed.PlayerId);
        Assert.Contains(nameof(PassPriorityCommand), refreshed.ExpectedKinds);
        AssertMonarchForEveryViewer(game, game.Alice.Id);

        await play.Answer(refreshed, new PassPriorityCommand());
        await departure.WaitAsync(HangGuard.Bound);
        Assert.Same(game.Alice, Assert.Single(changes).NewMonarch);
        var saved = Save(game);
        Assert.Single(saved.Log, a => a.Command is LoggedDeparture);
        var replayed = new List<MonarchChangedEvent>();
        using var copy = await GameFacade.FromSnapshot(saved, SuccessionTable,
            facade => facade.EventBus.Subscribe<MonarchChangedEvent>(replayed.Add)).WaitAsync(HangGuard.Bound);
        Assert.Same(copy.Alice, Assert.Single(replayed).NewMonarch);
        AssertMonarchForEveryViewer(copy, copy.Alice.Id);
        Assert.Equal(Position(game), Position(copy));
    }

    private static GameFacade CombatTable(bool faceDown = false, bool shiftFiringIds = false)
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Grizzly Bears", "Hill Giant"]), new Seat(), new Seat());
        if (faceDown)
            ((Permanent)table.In(table.Alice, ZoneType.Battlefield, "Hill Giant")).MarkFaceDown();
        var observer = new Creature("Combat observer", "{1}", 1, 3);
        var trigger = new TriggeredAbility(observer, table.Bob,
            new EventTriggerCondition<CombatDamageDealtEvent>((hit, _) =>
                hit.TargetPlayer == table.Bob && hit.Source.Name == "Grizzly Bears"),
            effects: [new Effect(CardTrigger, () => { })]);
        table.Facade.Place(table.Bob, observer, ZoneType.Battlefield);
        observer.Tap();
        observer.AddAbility(trigger);
        table.Facade.Triggers.RegisterTriggeredAbility(trigger);
        table.Facade.Game.BecomeMonarch(table.Bob);
        if (shiftFiringIds)
        {
            table.Facade.EventBus.Subscribe<StepStartedEvent>(step =>
            {
                if (step.StepType == StepStateType.BeginningOfCombat) _ = DeterministicIdScope.NewId();
            });
        }
        return table.Facade;
    }

    private static GameFacade DrawTable()
    {
        var table = LiveTable.Create(new Seat(), new Seat(), new Seat());
        var observer = new Creature("End-step observer", "{1}", 1, 3);
        var trigger = new TriggeredAbility(observer, table.Alice, Triggers.OnStepBegin(table.Alice, StepStateType.End),
            effects: [new Effect("Observe the end step", () => { })]);
        table.Facade.Place(table.Alice, observer, ZoneType.Battlefield);
        observer.AddAbility(trigger);
        table.Facade.Triggers.RegisterTriggeredAbility(trigger);
        table.Facade.Game.BecomeMonarch(table.Alice);
        return table.Facade;
    }

    private static GameFacade SuccessionTable()
    {
        var table = LiveTable.Create(new Seat(), new Seat(), new Seat()).Facade;
        table.Game.BecomeMonarch(table.Seats[2]);
        return table;
    }

    private static IReadOnlyList<StackObjectDto> AssertCombatStack(GameFacade game)
    {
        var stack = game.GetState().Stack;
        Assert.Equal(3, stack.Count);
        Assert.All(stack, o => Assert.Equal(game.Bob.Id, o.ControllerId));
        Assert.Null(Assert.Single(stack, o => o.Description == Giant).SourceCardId);
        Assert.Null(Assert.Single(stack, o => o.Description == Bears).SourceCardId);
        Assert.NotNull(Assert.Single(stack, o => o.Description == "Combat observer trigger").SourceCardId);
        return stack;
    }

    private static void AssertMonarchForEveryViewer(GameFacade game, Guid? monarch)
    {
        Assert.Equal(monarch, game.GetState().MonarchPlayerId);
        Assert.All(game.Seats, seat => Assert.Equal(monarch, game.GetStateFor(seat.Id)!.MonarchPlayerId));
    }

    private static GameSnapshot Save(GameFacade game) =>
        JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;

    private static string Position(GameFacade game) =>
        System.Text.RegularExpressions.Regex.Replace(
            StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount), "#[a-f0-9]{6}", "");

    private sealed class TablePlay : IDisposable
    {
        private readonly GameFacade _game;
        private readonly Channel<PromptDto> _prompts = Channel.CreateUnbounded<PromptDto>();
        private readonly IDisposable _subscription;

        internal TablePlay(GameFacade game)
        {
            _game = game;
            _subscription = game.SubscribePrompts(p => _prompts.Writer.TryWrite(p));
        }

        internal Task Start() => _game.StartFullGameAsync(firstPlayerSlot: 0, rng: new GameRandom(Seed)).WaitAsync(HangGuard.Bound);

        internal Task<PromptDto> Next() => _prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        internal Task Answer(PromptDto prompt, GameCommand command) =>
            Answer(prompt.PlayerId, command);

        internal Task Answer(Guid playerId, GameCommand command) =>
            _game.SubmitAsync(command with { PlayerId = playerId }).WaitAsync(HangGuard.Bound);

        internal async Task<PromptDto> Until(Func<PromptDto, bool> stop)
        {
            while (true)
            {
                var prompt = await Next();
                if (stop(prompt)) return prompt;
                GameCommand command = prompt.ExpectedKinds[0] switch
                {
                    nameof(MulliganCommand) => new MulliganCommand(true),
                    nameof(DeclareAttackersCommand) => new DeclareAttackersCommand(
                        _game.Alice.Zones.Battlefield.GetCards().Where(c => ((Card)c).PrintedName is "Grizzly Bears" or "Hill Giant" or "Fencing Ace")
                            .Select(c => new AttackerDeclarationDto(c.InstanceId, _game.Bob.Id)).ToArray()),
                    nameof(DeclareBlockersCommand) => new DeclareBlockersCommand([]),
                    nameof(ChooseTargetsCommand) => new ChooseTargetsCommand([prompt.Candidates!.Single().InstanceId]),
                    nameof(ChooseManaCommand) => new ChooseManaCommand([]),
                    _ when prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)) => new PassPriorityCommand(),
                    _ => throw new InvalidOperationException(string.Join(", ", prompt.ExpectedKinds)),
                };
                await Answer(prompt, command);
            }
        }

        public void Dispose() => _subscription.Dispose();
    }
}
