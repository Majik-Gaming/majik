using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class TriggeredLineReplayTests
{
    private const int Seed = 6296;

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task TwoUtvaraFiringsReplayTheirOwnAttackerBeforeOrderingAndOnTheStack(bool stacked, bool reverse)
    {
        static GameFacade Table() => LiveTable.Create(new Seat(), new Seat(), new Seat(),
            new Seat(Battlefield: [UtvaraHellkiteInAGameTests.Utvara, "Shivan Dragon", "Grizzly Bears"])).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Table();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 3, maxTurns: 1, rng: new GameRandom(Seed));
        var you = live.Seats[3];
        var utvara = you.Zones.Battlefield.CardsView.Single(card => card.Name == UtvaraHellkiteInAGameTests.Utvara);
        var shivan = you.Zones.Battlefield.CardsView.Single(card => card.Name == "Shivan Dragon");
        var bears = you.Zones.Battlefield.CardsView.Single(card => card.Name == "Grizzly Bears");

        var question = await Next(prompts);
        while (question.TriggerOptions is null)
        {
            var command = question.AttackOptions is null ? SnapshotReplayTests.NextCommand(live, question)
                : new DeclareAttackersCommand([new(utvara.InstanceId, live.Alice.Id), new(shivan.InstanceId, live.Bob.Id),
                    new(bears.InstanceId, live.Alice.Id)]);
            question = await Answer(live, prompts, question, command);
        }
        Assert.Equal(2, question.TriggerOptions.Count);
        Assert.Equal(you.Id, question.PlayerId);
        Assert.True(live.LiveStack.IsEmpty);
        var announced = question.TriggerOptions.Select(option => option.TriggerId).ToArray();
        var order = new OrderTriggersCommand(reverse ? announced.Reverse().ToArray() : announced);
        if (stacked) question = await Answer(live, prompts, question, order);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        var atPriority = stacked ? question : await Answer(live, prompts, question, order);
        var before = Identity(live);
        Assert.Equal(new[] { (utvara.InstanceId, live.Alice.Id), (shivan.InstanceId, live.Bob.Id) }.Order(),
            before.Select(x => (x.Attacker.CardId, x.Defender)).Order());
        var outcome = await Resolve(live, prompts, atPriority);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Table,
            f => f.SubscribePrompts(p => repeated.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await Next(repeated);
        while (repeated.Reader.TryRead(out var later)) restored = later;
        Assert.Equal(question.ExpectedKinds, restored.ExpectedKinds);
        Assert.Equal(question.TriggerOptions?.Select(option => option.TriggerId), restored.TriggerOptions?.Select(option => option.TriggerId));
        if (!stacked) restored = await Answer(replay, repeated, restored, order);
        Assert.Equal(before, Identity(replay));
        Assert.Equal(outcome, await Resolve(replay, repeated, restored));

        static (Guid Id, ObjectRef Source, ObjectRef Attacker, Guid Defender)[] Identity(GameFacade game) =>
            game.LiveStack.GetAll().Cast<TriggeredAbility>().Select(firing =>
            {
                Assert.Same(game.Seats[3], firing.Controller);
                return (firing.Id, firing.SourceObject!.Value, firing.TriggeringObject!.Object, firing.DefendingPlayer!.Id);
            }).ToArray();

        static async Task<string> Resolve(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt)
        {
            while (!game.LiveStack.IsEmpty) prompt = await Answer(game, prompts, prompt, new PassPriorityCommand());
            AttackingSubtypeTokenGame.UtvaraToken.Compare(game.Seats[3],
                game.Seats[3].Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken), 2);
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
        }
    }

    [Fact]
    public async Task AQualifiedAttackReplaysItsExactSelfStunAfterTheAttackWasDeclared()
    {
        const string name = "Pugnacious Hammerskull";
        static GameFacade Table() => LiveTable.Create(new Seat(Battlefield: [name]), new Seat()).Facade;
        static Permanent Attacker(GameFacade game) =>
            game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Single(card => card.Name == name);

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Table();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var question = await Next(prompts);
        while (live.LiveStack.Top is not TriggeredAbility)
        {
            var command = question.AttackOptions is null ? SnapshotReplayTests.NextCommand(live, question)
                : new DeclareAttackersCommand([new(Attacker(live).InstanceId, live.Bob.Id)]);
            question = await Answer(live, prompts, question, command);
        }
        var original = Assert.IsType<TriggeredAbility>(live.LiveStack.Top);
        Assert.Equal(Attacker(live).Ref, original.SourceObject);
        Assert.Equal(0, Attacker(live).Counters.Count(CounterType.Stun));
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Table,
            f => f.SubscribePrompts(p => repeated.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var offer = await Next(repeated);
        while (repeated.Reader.TryRead(out var later)) offer = later;
        var restored = Assert.IsType<TriggeredAbility>(replay.LiveStack.Top);
        Assert.Equal((original.Id, original.SourceObject, original.Controller.Id), (restored.Id, restored.SourceObject, restored.Controller.Id));
        Assert.Equal(question.ExpectedKinds, offer.ExpectedKinds);
        Assert.Equal(await Finish(live, prompts, question), await Finish(replay, repeated, offer));

        static async Task<string> Finish(GameFacade game, Channel<PromptDto> from, PromptDto prompt)
        {
            while (game.LiveStack.Count != 0)
                prompt = await Answer(game, from, prompt, new PassPriorityCommand());
            Assert.Equal(1, Attacker(game).Counters.Count(CounterType.Stun));
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
        }
    }

    [Theory]
    [InlineData("Colossal Majesty", false)]
    [InlineData("Garruk's Uprising", true)]
    public async Task AnInterveningIfOnTheStack_ReplaysItsRecordedControllerAndDraw(string name, bool enters)
    {
        GameFacade Table() => LiveTable.Create(enters
            ? new Seat(Hand: [name], Battlefield: ["Rumbling Baloth", "Forest", "Forest", "Forest"])
            : new Seat(Battlefield: [name, "Serra Angel"]), new Seat()).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Table();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var question = await Next(prompts);
        while (live.LiveStack.Top is not TriggeredAbility)
        {
            var card = enters ? live.Alice.Zones.Hand.CardsView.FirstOrDefault(card => card.Name == name) : null;
            var canCast = card is not null && question.LegalActions?.CastableCardIds.Contains(card.InstanceId) == true;
            var command = canCast ? LiveTable.Cast(card!)
                : question.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : SnapshotReplayTests.NextCommand(live, question);
            question = await Answer(live, prompts, question, command);
        }
        var firing = Assert.IsType<TriggeredAbility>(live.LiveStack.Top);
        Assert.Equal(name, ((ICard)firing.Source).Name);
        Assert.Same(live.Alice, firing.ControllerWhenTriggered);
        var hand = live.Alice.Zones.Hand.Count;
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var expected = await Resolve(live, prompts, question, hand);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Table,
            f => f.SubscribePrompts(p => repeated.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await Next(repeated);
        while (repeated.Reader.TryRead(out var later)) restored = later;
        Assert.Equal(question.PlayerId, restored.PlayerId);
        Assert.Equal(question.ExpectedKinds, restored.ExpectedKinds);
        Assert.Equal(expected, await Resolve(replay, repeated, restored, hand));

        static async Task<string> Resolve(GameFacade game, Channel<PromptDto> from, PromptDto prompt, int hand)
        {
            while (game.LiveStack.Count != 0)
                prompt = await Answer(game, from, prompt, new PassPriorityCommand());
            Assert.Equal(hand + 1, game.Alice.Zones.Hand.Count);
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
        }
    }

    // CR 603.4: a claimed condition is asked again on resolution in the replayed game as in the saved one.
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task AClaimedConditionWaitingOnTheStack_ReplaysItsSecondAsking(int seats)
    {
        const string name = "Scute Mob";
        GameFacade Table() => LiveTable.CreateWithRepository(Majik.Core.CardData.EmbeddedCardRepository.Shared, [.. Enumerable.Range(0, seats).Select(seat => seat == 0
            ? new Seat(Battlefield: [name, "Forest", "Forest", "Forest", "Forest", "Forest"])
            : new Seat())]).Facade;
        static int Counters(GameFacade game) => game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Single(card => card.Name == name).Counters.Count(CounterType.PlusOnePlusOne);

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Table();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var question = await Next(prompts);
        while (live.LiveStack.Top is not TriggeredAbility)
            question = await Answer(live, prompts, question, SnapshotReplayTests.NextCommand(live, question));
        Assert.Equal(0, Counters(live));
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var expected = await Resolve(live, prompts, question);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Table,
            f => f.SubscribePrompts(p => repeated.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await Next(repeated);
        while (repeated.Reader.TryRead(out var later)) restored = later;
        Assert.Equal(question.ExpectedKinds, restored.ExpectedKinds);
        Assert.Equal(expected, await Resolve(replay, repeated, restored));

        static async Task<string> Resolve(GameFacade game, Channel<PromptDto> from, PromptDto prompt)
        {
            while (game.LiveStack.Count != 0)
                prompt = await Answer(game, from, prompt, new PassPriorityCommand());
            Assert.Equal(4, Counters(game));
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
        }
    }

    // CR 603.3a-d. The fourth seat orders its two triggers and chooses their targets before priority.
    // Restart at each kind of question, including the second target with the first trigger already stacked.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task FourSeats_SaveDuringAnnouncement_ReplaysTheSameQuestionAndResult(int checkpoint)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 3, maxTurns: 2, rng: new GameRandom(Seed));

        var question = await Next(prompts);
        while (!question.ExpectedKinds.Contains(nameof(OrderTriggersCommand)))
            question = await Answer(live, prompts, question, SnapshotReplayTests.NextCommand(live, question));
        var order = question.TriggerOptions!.Reverse().Select(o => o.SourceInstanceId).ToArray();
        for (var i = 0; i < checkpoint; i++)
            question = await Announce(live, prompts, question, i);

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var expected = await Finish(live, prompts, question, checkpoint, order);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            f => f.SubscribePrompts(p => repeated.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await Next(repeated);
        while (repeated.Reader.TryRead(out var later)) restored = later;
        Assert.Equal(question.PlayerId, restored.PlayerId);
        Assert.Equal(question.ExpectedKinds, restored.ExpectedKinds);
        Assert.Equal(question.TriggerOptions?.Select(o => o.TriggerId), restored.TriggerOptions?.Select(o => o.TriggerId));
        Assert.Equal(question.Candidates?.Select(c => c.InstanceId), restored.Candidates?.Select(c => c.InstanceId));
        Assert.Equal(expected, await Finish(replay, repeated, restored, checkpoint, order));
    }

    // #6297, CR 603.3b, 603.3d: an artifact creature enters and two abilities that watch for one wait together. A human seat
    // orders them and names each target; a save at each of those questions asks the same one again and ends the same.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task AnEntryThatTriggersTwoAbilities_SavedAtEachQuestion_ReplaysTheSameGame(int checkpoint)
    {
        static GameFacade Table() => LiveTable.Create(
            new Seat(Hand: ["Ornithopter"], Battlefield: ["Mm'menon, Uthros Exile", "Thopter Architect", "Grizzly Bears"]),
            new Seat(Battlefield: ["Hill Giant"])).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Table();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));

        var question = await Next(prompts);
        var cast = false;
        while (!question.ExpectedKinds.Contains(nameof(OrderTriggersCommand)))
        {
            var thopter = live.Alice.Zones.Hand.CardsView.FirstOrDefault(c => c.Name == "Ornithopter");
            var offered = !cast && thopter is not null && question.PlayerId == live.Alice.Id
                && live.GetState().Phase == nameof(Majik.Core.StateMachine.StepStateType.PreCombatMain) && question.ExpectedKinds.Contains(nameof(CastSpellCommand));
            cast |= offered;
            question = await Answer(live, prompts, question, offered
                ? new CastSpellCommand(thopter!.InstanceId, [], null, null) : SnapshotReplayTests.NextCommand(live, question));
        }
        for (var i = 0; i < checkpoint; i++) question = await Reply(live, prompts, question);

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var expected = await End(live, prompts, question);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Table,
            f => f.SubscribePrompts(p => repeated.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await Next(repeated);
        while (repeated.Reader.TryRead(out var later)) restored = later;
        Assert.Equal(question.ExpectedKinds, restored.ExpectedKinds);
        Assert.Equal(question.Candidates?.Select(c => c.InstanceId), restored.Candidates?.Select(c => c.InstanceId));
        Assert.Equal(expected, await End(replay, repeated, restored));

        static Creature Bear(GameFacade game) =>
            (Creature)game.Alice.Zones.Battlefield.CardsView.Single(c => c.Name == "Grizzly Bears");

        static Task<PromptDto> Reply(GameFacade game, Channel<PromptDto> from, PromptDto prompt) => Answer(game, from, prompt,
            prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))
                ? new ChooseTargetsCommand([Bear(game).InstanceId]) : SnapshotReplayTests.NextCommand(game, prompt));

        static async Task<string> End(GameFacade game, Channel<PromptDto> from, PromptDto prompt)
        {
            while (prompt.ExpectedKinds.Contains(nameof(OrderTriggersCommand)) || prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))
                || game.LiveStack.Count != 0)
                prompt = await Reply(game, from, prompt);
            Assert.Equal((3, 3), (Bear(game).GetEffectivePower(), Bear(game).GetEffectiveToughness()));
            Assert.True(Bear(game).HasEffectiveKeyword("Flying"));
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
        }
    }

    // CR 603.3b: one cast satisfies both types. Save with the spell on the stack and the triggers either
    // waiting for an ordering decision or already above it in the chosen order.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FourthSeatReplaysBothDrawsWithTheCastingSpellOnTheStack(bool ordered)
    {
        static GameFacade Table() => LiveTable.Create(new Seat(), new Seat(), new Seat(),
            new Seat(Hand: ["Ornithopter"], Battlefield: ["Beast Whisperer", "Vedalken Archmage"])).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Table();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var caster = live.Seats[3];
        var thopter = caster.Zones.Hand.CardsView.Single(c => c.Name == "Ornithopter");
        await live.StartFullGameAsync(firstPlayerSlot: 3, maxTurns: 1, rng: new GameRandom(Seed));

        var question = await Next(prompts);
        while (!question.ExpectedKinds.Contains(nameof(OrderTriggersCommand)))
        {
            var offered = question.PlayerId == caster.Id && thopter.Zone == Zones.ZoneType.Hand
                && live.CurrentPhase == Majik.Core.StateMachine.StepStateType.PreCombatMain
                && question.ExpectedKinds.Contains(nameof(CastSpellCommand));
            question = await Answer(live, prompts, question, offered
                ? new CastSpellCommand(thopter.InstanceId, [], null, null)
                : SnapshotReplayTests.NextCommand(live, question));
        }
        var orderedTriggers = question.TriggerOptions!.Reverse().ToArray();
        var order = orderedTriggers.Select(o => o.TriggerId).ToArray();
        Assert.Equal(2, order.Length);
        Assert.Equal(1, live.LiveStack.Count);
        var expectedDraws = caster.Zones.Library.CardsView.Take(2).Select(c => c.InstanceId).ToArray();
        if (ordered) question = await SubmitOrder(live, prompts, question);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        var expected = await FinishDraws(live, prompts, question);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Table,
            f => f.SubscribePrompts(p => repeated.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await Next(repeated);
        while (repeated.Reader.TryRead(out var later)) restored = later;
        Assert.Equal(question.PlayerId, restored.PlayerId);
        Assert.Equal(question.ExpectedKinds, restored.ExpectedKinds);
        Assert.Equal(question.TriggerOptions?.Select(o => o.TriggerId), restored.TriggerOptions?.Select(o => o.TriggerId));
        Assert.Equal(expected, await FinishDraws(replay, repeated, restored));

        Task<PromptDto> SubmitOrder(GameFacade game, Channel<PromptDto> from, PromptDto prompt) =>
            Answer(game, from, prompt, new OrderTriggersCommand(order));

        async Task<string> FinishDraws(GameFacade game, Channel<PromptDto> from, PromptDto prompt)
        {
            var fourthSeat = game.Seats[3];
            if (!ordered) prompt = await SubmitOrder(game, from, prompt);
            Assert.Equal(3, game.LiveStack.Count);
            var stack = game.LiveStack.GetAll().ToArray();
            Assert.Equal(orderedTriggers.Select(o => o.SourceInstanceId),
                stack.Skip(1).Cast<TriggeredAbility>().Select(a => (Guid?)((ICard)a.Source).InstanceId));
            Assert.Equal("Ornithopter", Assert.IsType<Majik.Core.Spells.Spell>(stack[0]).Card.Name);
            while (game.LiveStack.Count > 1)
                prompt = await Answer(game, from, prompt, new PassPriorityCommand());
            Assert.Equal(expectedDraws, fourthSeat.Zones.Hand.CardsView.TakeLast(2).Select(c => c.InstanceId));
            Assert.Equal("Ornithopter", Assert.IsType<Majik.Core.Spells.Spell>(game.LiveStack.Top).Card.Name);
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
        }
    }

    private static GameFacade Position() => LiveTable.Create(
        new Seat(Battlefield: ["Grizzly Bears"]), new Seat(Battlefield: ["Grizzly Bears"]),
        new Seat(Battlefield: ["Grizzly Bears"]),
        new Seat(Battlefield: ["Eidolon of Inspiration", "Luminarch Aspirant", "Grizzly Bears"])).Facade;

    [Fact]
    public async Task TokenCreation_ReplaysFromTheOrderOfTwoWaitingCreatureEntryTriggers()
    {
        static GameFacade Table() => LiveTable.Create(new Seat(Hand: ["Universal Automaton"],
            Battlefield: ["Lathliss, Dragon Queen", "Knightfisher", "Forest"]), new Seat()).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Table();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var question = await Next(prompts);
        var cast = false;
        while (!question.ExpectedKinds.Contains(nameof(OrderTriggersCommand)))
        {
            var entrant = live.Alice.Zones.Hand.CardsView.FirstOrDefault(c => c.Name == "Universal Automaton");
            var offered = !cast && entrant is not null && question.PlayerId == live.Alice.Id
                && live.CurrentPhase == Majik.Core.StateMachine.StepStateType.PreCombatMain
                && question.ExpectedKinds.Contains(nameof(CastSpellCommand));
            cast |= offered;
            var answer = offered ? LiveTable.Cast(entrant!)
                : question.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : SnapshotReplayTests.NextCommand(live, question);
            question = await Answer(live, prompts, question, answer);
        }

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var expected = await FinishTokens(live, prompts, question);
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Table,
            f => f.SubscribePrompts(p => repeated.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await Next(repeated);
        while (repeated.Reader.TryRead(out var later)) restored = later;
        Assert.Equal(question.TriggerOptions?.Select(o => o.TriggerId), restored.TriggerOptions?.Select(o => o.TriggerId));
        Assert.Equal(expected, await FinishTokens(replay, repeated, restored));

        static async Task<string> FinishTokens(GameFacade game, Channel<PromptDto> channel, PromptDto prompt)
        {
            Assert.Equal(2, prompt.TriggerOptions!.Count);
            var order = prompt.TriggerOptions.Reverse().Select(o => o.TriggerId).ToArray();
            prompt = await Answer(game, channel, prompt, new OrderTriggersCommand(order));
            while (game.LiveStack.Count != 0)
                prompt = await Answer(game, channel, prompt, SnapshotReplayTests.NextCommand(game, prompt));
            var tokens = game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken).ToArray();
            Assert.Equal(2, tokens.Length);
            Assert.Contains(tokens, card => card.HasSubtype(Majik.Core.Cards.Types.CardSubtype.Dragon) && card.GetEffectivePower() == 5);
            Assert.Contains(tokens, card => card.HasSubtype(Majik.Core.Cards.Types.CardSubtype.Fish) && card.GetEffectivePower() == 1);
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWaitingOptionalDrawQuestion_ReplaysTheSameAnswer(bool accept)
    {
        static GameFacade Table() => LiveTable.Create(new Seat(Hand: ["Hill Giant"],
            Battlefield: ["Garruk's Packleader", "Mountain", "Mountain", "Mountain", "Mountain"]), new Seat()).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Table();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var question = await Next(prompts);
        var cast = false;
        while (!question.ExpectedKinds.Contains(nameof(ChooseYesNoCommand)))
        {
            var entrant = live.Alice.Zones.Hand.CardsView.FirstOrDefault(c => c.Name == "Hill Giant");
            var offered = !cast && entrant is not null && question.PlayerId == live.Alice.Id
                && live.CurrentPhase == Majik.Core.StateMachine.StepStateType.PreCombatMain
                && question.ExpectedKinds.Contains(nameof(CastSpellCommand));
            cast |= offered;
            var answer = offered ? LiveTable.Cast(entrant!)
                : question.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : SnapshotReplayTests.NextCommand(live, question);
            question = await Answer(live, prompts, question, answer);
        }
        Assert.Equal(live.Alice.Id, question.PlayerId);
        Assert.Equal("Garruk's Packleader: draw a card?", question.YesNoView!.Question);
        var hand = live.Alice.Zones.Hand.Count;
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;

        var expected = await Finish(live, prompts, question);
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Table,
            f => f.SubscribePrompts(p => repeated.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await Next(repeated);
        while (repeated.Reader.TryRead(out var later)) restored = later;
        Assert.Equal(question.PlayerId, restored.PlayerId);
        Assert.Equal(question.YesNoView, restored.YesNoView);
        Assert.Equal(expected, await Finish(replay, repeated, restored));

        async Task<string> Finish(GameFacade game, Channel<PromptDto> channel, PromptDto choice)
        {
            await Answer(game, channel, choice, new ChooseYesNoCommand(accept));
            Assert.Equal(hand + (accept ? 1 : 0), game.Alice.Zones.Hand.Count);
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWaitingOptionalCastCounterQuestion_ReplaysTheSameAnswer(bool accept)
    {
        static GameFacade Table() => LiveTable.Create(new Seat(Battlefield: ["Taurean Mauler"]), new Seat(), new Seat(),
            new Seat(Hand: ["Ornithopter"])).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Table();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var caster = live.Seats[3];
        var spell = caster.Zones.Hand.CardsView.Single(c => c.Name == "Ornithopter");
        await live.StartFullGameAsync(firstPlayerSlot: 3, maxTurns: 1, rng: new GameRandom(Seed));
        var prompt = await Next(prompts);
        var cast = false;
        while (!prompt.ExpectedKinds.Contains(nameof(ChooseYesNoCommand)))
        {
            var offered = !cast && prompt.PlayerId == caster.Id
                && prompt.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true;
            cast |= offered;
            prompt = await Answer(live, prompts, prompt, offered
                ? LiveTable.Cast(spell) : SnapshotReplayTests.NextCommand(live, prompt));
        }
        Assert.Equal(live.Alice.Id, prompt.PlayerId);
        Assert.Equal("Taurean Mauler: put a +1/+1 counter on this creature?", prompt.YesNoView!.Question);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var expected = await Finish(live, prompts, prompt);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Table,
            f => f.SubscribePrompts(p => repeated.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await Next(repeated);
        while (repeated.Reader.TryRead(out var later)) restored = later;
        Assert.Equal(prompt.PlayerId, restored.PlayerId);
        Assert.Equal(prompt.YesNoView, restored.YesNoView);
        Assert.Equal(expected, await Finish(replay, repeated, restored));

        async Task<string> Finish(GameFacade game, Channel<PromptDto> channel, PromptDto choice)
        {
            await Answer(game, channel, choice, new ChooseYesNoCommand(accept));
            var bearer = (Permanent)game.Alice.Zones.Battlefield.CardsView.Single(c => c.Name == "Taurean Mauler");
            Assert.Equal(accept ? 3 : 2, bearer.GetEffectivePower());
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
        }
    }

    [Fact]
    public async Task AMandatoryCastCounterOnTheStackReplaysWithoutAnOptionalQuestion()
    {
        const string hydra = "Managorger Hydra";
        static GameFacade Table() => LiveTable.Create(new Seat(Battlefield: [hydra]), new Seat(), new Seat(),
            new Seat(Hand: ["Ornithopter"])).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Table();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var caster = live.Seats[3];
        var spell = caster.Zones.Hand.CardsView.Single(c => c.Name == "Ornithopter");
        await live.StartFullGameAsync(firstPlayerSlot: 3, maxTurns: 1, rng: new GameRandom(Seed));
        var prompt = await Next(prompts);
        while (prompt.PlayerId != caster.Id || prompt.LegalActions?.CastableCardIds.Contains(spell.InstanceId) != true)
            prompt = await Answer(live, prompts, prompt, SnapshotReplayTests.NextCommand(live, prompt));
        prompt = await Answer(live, prompts, prompt, LiveTable.Cast(spell));

        var firing = Assert.IsType<TriggeredAbility>(live.LiveStack.Top);
        Assert.Equal(hydra, ((ICard)firing.Source).Name);
        Assert.Same(live.Alice, firing.ControllerWhenTriggered);
        Assert.Null(firing.OptionalPrompt);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var outcome = await Resolve(live, prompts, prompt);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Table,
            f => f.SubscribePrompts(p => repeated.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await Next(repeated);
        while (repeated.Reader.TryRead(out var later)) restored = later;
        Assert.Equal(prompt.PlayerId, restored.PlayerId);
        Assert.Equal(prompt.ExpectedKinds, restored.ExpectedKinds);
        Assert.Equal(firing.Id, Assert.IsType<TriggeredAbility>(replay.LiveStack.Top).Id);
        Assert.Equal(outcome, await Resolve(replay, repeated, restored));

        static async Task<string> Resolve(GameFacade game, Channel<PromptDto> from, PromptDto current)
        {
            while (game.LiveStack.Count != 0)
            {
                Assert.DoesNotContain(nameof(ChooseYesNoCommand), current.ExpectedKinds);
                current = await Answer(game, from, current, new PassPriorityCommand());
            }
            var bearer = (Permanent)game.Alice.Zones.Battlefield.CardsView.Single(c => c.Name == hydra);
            Assert.Equal((2, 2), (bearer.GetEffectivePower(), bearer.GetEffectiveToughness()));
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
        }
    }

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }

    private static Creature Bears(GameFacade game) =>
        (Creature)game.Seats[3].Zones.Battlefield.CardsView.Single(c => c.Name == "Grizzly Bears");

    private static Task<PromptDto> Announce(GameFacade game, Channel<PromptDto> prompts, PromptDto question, int index)
    {
        Assert.Equal(game.Seats[3].Id, question.PlayerId);
        Assert.Equal(2, Bears(game).GetEffectivePower());
        if (index == 0)
        {
            Assert.Contains(nameof(OrderTriggersCommand), question.ExpectedKinds);
            Assert.Equal(2, question.TriggerOptions!.Count);
            return Answer(game, prompts, question, new OrderTriggersCommand(
                question.TriggerOptions.Select(o => o.TriggerId).Reverse().ToArray()));
        }
        Assert.Equal(index - 1, game.LiveStack.Count);
        Assert.Contains(nameof(ChooseTargetsCommand), question.ExpectedKinds);
        Assert.DoesNotContain(nameof(CancelCastCommand), question.ExpectedKinds);
        Assert.Equal((1, 1), (question.TargetsView!.MinTargets, question.TargetsView.MaxTargets));
        Assert.Equal(game.Seats[3].Zones.Battlefield.CardsView.Select(c => c.InstanceId).Order(),
            question.Candidates!.Select(c => c.InstanceId).Order());
        return Answer(game, prompts, question, new ChooseTargetsCommand([Bears(game).InstanceId]));
    }

    private static async Task<string> Finish(GameFacade game, Channel<PromptDto> prompts, PromptDto question,
        int index, Guid?[] order)
    {
        for (; index <= 2; index++) question = await Announce(game, prompts, question, index);
        Assert.Equal(2, game.LiveStack.Count);
        Assert.Equal(order, game.LiveStack.GetAll().Cast<TriggeredAbility>().Select(a => (Guid?)((ICard)a.Source).InstanceId));
        foreach (var entry in game.LiveStack.GetAll())
        {
            var ability = Assert.IsType<TriggeredAbility>(entry);
            Assert.Same(game.Seats[3], ability.Controller);
            Assert.Same(Bears(game), Assert.Single(Assert.Single(ability.ChosenTargets)));
        }
        while (game.LiveStack.Count != 0)
            question = await Answer(game, prompts, question, new PassPriorityCommand());
        Assert.Equal((5, 3), (Bears(game).GetEffectivePower(), Bears(game).GetEffectiveToughness()));
        return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
    }
}
