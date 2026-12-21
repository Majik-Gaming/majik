using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Stack;
using Majik.Core.StateMachine;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class TargetlessTriggerModeReplayTests
{
    private const int Seed = 6586;
    private const string Copier = "Fixture Copier";

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(0, true)]
    [InlineData(1, true)]
    public async Task AFourthSeatsChoiceReplaysAtAnnouncementAndAtPriority(int mode, bool stacked)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 3, maxTurns: 1, rng: new GameRandom(Seed));
        var prompt = await Next(prompts);
        while (prompt.ModeOptions is null)
            prompt = await Answer(live, prompts, prompt, SnapshotReplayTests.NextCommand(live, prompt));
        Assert.Equal(live.Seats[3].Id, prompt.PlayerId);
        Assert.Contains(nameof(ChooseModeCommand), prompt.ExpectedKinds);
        Assert.Equal(new ModeOptionDto[] { new(0, "Gain 3 life."), new(1, "Draw a card.") }, prompt.ModeOptions);
        Assert.True(live.LiveStack.IsEmpty);
        var before = (live.Seats[3].LifeTotal, live.Seats[3].Zones.Hand.Count);
        var ready = stacked ? await Choose(live, prompts, prompt, mode) : prompt;
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var atPriority = stacked ? ready : await Choose(live, prompts, ready, mode);
        var identity = Identity(live, mode);
        var expected = await Resolve(live, prompts, atPriority, before, mode);

        using var again = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            f => f.SubscribePrompts(p => repeated.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await Next(repeated);
        while (repeated.Reader.TryRead(out var later)) restored = later;
        Assert.Equal(ready.PlayerId, restored.PlayerId);
        Assert.Equal(ready.ExpectedKinds, restored.ExpectedKinds);
        Assert.Equal(ready.ModeOptions, restored.ModeOptions);
        var replayPriority = stacked ? restored : await Choose(replay, repeated, restored, mode);
        Assert.Equal(identity, Identity(replay, mode));
        Assert.Equal(expected, await Resolve(replay, repeated, replayPriority, before, mode));
    }

    [Theory]
    [InlineData(0, 3)]
    [InlineData(1, 3)]
    [InlineData(0, 4)]
    [InlineData(1, 4)]
    public async Task ARealCopyReplaysTheOriginalAnswerUnderTheCopyControllersPriority(int mode, int seats)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position(addCopier: true, seats: seats);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: seats - 1, maxTurns: 1, rng: new GameRandom(Seed));
        var prompt = await Next(prompts);
        while (prompt.ModeOptions is null)
            prompt = await Answer(live, prompts, prompt, SnapshotReplayTests.NextCommand(live, prompt));
        Assert.Equal(live.Seats[^1].Id, prompt.PlayerId);
        var priority = await Choose(live, prompts, prompt, mode);
        var original = Identity(live, mode);
        var copierSeat = live.Seats[1];
        while (priority.PlayerId != copierSeat.Id)
            priority = await Answer(live, prompts, priority, new PassPriorityCommand());
        var copier = Assert.Single(copierSeat.Zones.Battlefield.GetCards(), card => card.Name == Copier);
        var action = Assert.Single(copier.Abilities.OfType<ActivatedAbility>());
        priority = await Answer(live, prompts, priority, new ActivateAbilityCommand(copier.InstanceId, action.Id));
        while (live.LiveStack.Top is ActivatedAbility)
        {
            Assert.Null(priority.ModeOptions);
            priority = await Answer(live, prompts, priority, new PassPriorityCommand());
        }
        Assert.Null(priority.ModeOptions);
        var copy = Identity(live, mode);
        Assert.NotEqual(original.Entry, copy.Entry);
        Assert.NotEqual(original.ReplaySlot, copy.ReplaySlot);
        Assert.Equal(new[] { original.Entry, copy.Entry }, live.LiveStack.GetEntryIds());
        Assert.Same(copierSeat, live.LiveStack.Top!.Controller);
        var before = live.Seats.Select(seat => (seat.LifeTotal, seat.Zones.Hand.Count)).ToArray();
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        Assert.Single(saved.Log, action => action.Command is ChooseModeCommand);
        var expected = await ResolveCopiedMode(live, prompts, priority, before, mode);

        using var again = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, () => Position(addCopier: true, seats: seats),
            f => f.SubscribePrompts(p => repeated.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await Next(repeated);
        while (repeated.Reader.TryRead(out var later)) restored = later;
        Assert.Equal(priority.PlayerId, restored.PlayerId);
        Assert.Equal(priority.ExpectedKinds, restored.ExpectedKinds);
        Assert.Null(restored.ModeOptions);
        Assert.Equal(copy, Identity(replay, mode));
        Assert.Equal(new[] { original.Entry, copy.Entry }, replay.LiveStack.GetEntryIds());
        Assert.Same(replay.Seats[1], replay.LiveStack.Top!.Controller);
        Assert.Equal(expected, await ResolveCopiedMode(replay, repeated, restored, before, mode));
    }

    [Fact]
    public async Task ASecondUpkeepUsesANewFiringAndReplaysItAtPriority()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 3, maxTurns: 5, rng: new GameRandom(Seed));

        var offer = await Next(prompts);
        while (offer.ModeOptions is null)
            offer = await Answer(live, prompts, offer, SnapshotReplayTests.NextCommand(live, offer));
        var priority = await Choose(live, prompts, offer, 0);
        var first = Identity(live, 0);
        offer = priority;
        while (offer.ModeOptions is null)
            offer = await Answer(live, prompts, offer, SnapshotReplayTests.NextCommand(live, offer));
        Assert.True(live.LiveStack.IsEmpty);
        await Choose(live, prompts, offer, 1);
        var second = Identity(live, 1);
        Assert.NotEqual(first.Entry, second.Entry);
        Assert.NotEqual(first.ReplaySlot, second.ReplaySlot);

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        using var again = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            f => f.SubscribePrompts(p => repeated.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await Next(repeated);
        while (repeated.Reader.TryRead(out var later)) restored = later;
        Assert.Null(restored.ModeOptions);
        Assert.Equal(second, Identity(replay, 1));
        var before = (replay.Seats[3].LifeTotal, replay.Seats[3].Zones.Hand.Count);
        await Resolve(replay, repeated, restored, before, 1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReplayRebuildsTurnHistoryFromAnnouncedChoices(bool stacked)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = TurnHistoryPosition();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(maxTurns: 1, rng: new GameRandom(Seed)).WaitAsync(HangGuard.Bound);

        var first = await Next(prompts);
        while (first.ModeOptions is null)
            first = await Answer(live, prompts, first, SnapshotReplayTests.NextCommand(live, first));
        Assert.All(first.ModeOptions, option => Assert.True(option.IsChoosable));

        var second = await Answer(live, prompts, first, new ChooseModeCommand(0));
        var firstIdentity = Identity(live, 0);
        CheckSecondOffer(second);
        var atCheckpoint = stacked ? await Choose(live, prompts, second, 1) : second;
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var priority = stacked ? atCheckpoint : await Choose(live, prompts, atCheckpoint, 1);
        var secondIdentity = Identity(live, 1);
        var before = (live.Alice.LifeTotal, live.Alice.Zones.Hand.Count);
        var expected = await ResolveBoth(live, prompts, priority, before);

        using var again = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var repeated = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, TurnHistoryPosition,
            f => f.SubscribePrompts(prompt => repeated.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var restored = await Next(repeated);
        while (repeated.Reader.TryRead(out var later)) restored = later;
        if (!stacked)
        {
            CheckSecondOffer(restored);
            Assert.Equal(firstIdentity, Identity(replay, 0));
            restored = await Choose(replay, repeated, restored, 1);
        }
        Assert.Equal(secondIdentity, Identity(replay, 1));
        Assert.Equal(expected, await ResolveBoth(replay, repeated, restored, before));

        static void CheckSecondOffer(PromptDto offer)
        {
            Assert.Collection(offer.ModeOptions!,
                mode =>
                {
                    Assert.Equal(0, mode.Index);
                    Assert.False(mode.IsChoosable);
                    Assert.Contains("chosen this turn", mode.UnavailableReason);
                },
                mode => Assert.Equal(new ModeOptionDto(1, "Draw a card."), mode));
        }

        static async Task<string> ResolveBoth(GameFacade game, Channel<PromptDto> prompts, PromptDto priority,
            (int Life, int Hand) before)
        {
            Assert.Equal(2, game.LiveStack.Count);
            while (!game.LiveStack.IsEmpty)
            {
                Assert.Null(priority.ModeOptions);
                priority = await Answer(game, prompts, priority, new PassPriorityCommand());
            }
            Assert.Equal((before.Life + 3, before.Hand + 1), (game.Alice.LifeTotal, game.Alice.Zones.Hand.Count));
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
        }
    }

    private static GameFacade TurnHistoryPosition()
    {
        var facade = LiveTable.Create(new Seat(), new Seat(), new Seat()).Facade;
        var modes = new EffectDef.Modal(1, 1, Seq.Of(
            new ModeDef("Gain 3 life.", default, new EffectDef.GainLife(new QuantityDef.Fixed(3))),
            new ModeDef("Draw a card.", default, new EffectDef.Draw(new QuantityDef.Fixed(1)))));
        var frame = new TriggeredAbilityDef(
            new TriggerDef.ObjectEnters(TriggerPlayer.You, ObjectFilter.Is(CardType.Creature)), modes)
            { EachModeOncePerTurn = true };
        var definition = CardDefinition.Enchantment("Fixture Mode History", "{1}").WithAbility(frame).Build();
        facade.Game.Place(facade.Alice, DefinitionBuild.Build(definition, facade.Alice), ZoneType.Battlefield);
        using var scope = facade.Game.EnterScope();
        var moves = Enumerable.Range(0, 3).Select(_ =>
        {
            var card = facade.Game.CreateCard(facade.Alice, "Grizzly Bears");
            facade.Game.Place(facade.Alice, card, ZoneType.Hand);
            return new ZoneMove(card, ZoneType.Battlefield, facade.Alice);
        }).ToArray();
        facade.Game.Services.Zones.MoveCardsTo(moves);
        return facade;
    }

    private static GameFacade Position() => Position(addCopier: false);

    private static GameFacade Position(bool addCopier, int seats = 4)
    {
        var table = seats == 4 ? LiveTable.Create(new Seat(), new Seat(), new Seat(), new Seat())
            : LiveTable.Create(new Seat(), new Seat(), new Seat());
        var facade = table.Facade;
        var controller = facade.Seats[^1];
        var mode = new EffectDef.Modal(1, 1, Seq.Of(
            new ModeDef("Gain 3 life.", default, new EffectDef.GainLife(new QuantityDef.Fixed(3))),
            new ModeDef("Draw a card.", default, new EffectDef.Draw(new QuantityDef.Fixed(1)))));
        var frame = new TriggeredAbilityDef(new TriggerDef.YourStep(StepStateType.Upkeep), mode);
        var source = DefinitionBuild.Build(CardDefinition.Enchantment("Fixture Choice", "{1}").WithAbility(frame).Build(), controller);
        facade.Game.Place(controller, source, ZoneType.Battlefield);
        if (addCopier)
        {
            var copyController = facade.Seats[1];
            var copier = (Permanent)DefinitionBuild.Build(CardDefinition.Artifact(Copier, "{1}").Build(), copyController);
            copier.AddAbility(new ActivatedAbility(copier, copyController, effects: [Fx.Inline("Copy the announced ability", () =>
            {
                var original = facade.LiveStack.TargetableEntries().OfType<StackEntry>().Single();
                OntoTheStack.CopyTriggeredMode(facade.LiveStack, original, copyController, facade.EventBus);
            })]));
            facade.Game.Place(copyController, copier, ZoneType.Battlefield);
        }
        return facade;
    }

    private static async Task<PromptDto> Choose(GameFacade game, Channel<PromptDto> prompts, PromptDto offer, int mode)
    {
        var priority = await Answer(game, prompts, offer, new ChooseModeCommand(mode));
        Assert.Contains(nameof(PassPriorityCommand), priority.ExpectedKinds);
        Assert.Null(priority.ModeOptions);
        return priority;
    }

    private static (Guid Entry, Guid Trigger, int? ReplaySlot) Identity(GameFacade game, int mode)
    {
        var trigger = Assert.IsType<TriggeredAbility>(game.LiveStack.Top);
        var entry = game.LiveStack.TopEntryId!.Value;
        Assert.Equal(mode, Assert.Single(trigger.ModeOfEntry(entry)!.Value.Choice));
        return (entry, trigger.Id, trigger.ReplayTriggerSlot);
    }

    private static async Task<string> Resolve(GameFacade game, Channel<PromptDto> prompts, PromptDto priority,
        (int Life, int Hand) before, int mode)
    {
        while (!game.LiveStack.IsEmpty)
        {
            Assert.Null(priority.ModeOptions);
            priority = await Answer(game, prompts, priority, new PassPriorityCommand());
        }
        Assert.Equal(mode == 0 ? (before.Life + 3, before.Hand) : (before.Life, before.Hand + 1),
            (game.Seats[3].LifeTotal, game.Seats[3].Zones.Hand.Count));
        return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }

    private static async Task<string> ResolveCopiedMode(GameFacade game, Channel<PromptDto> prompts, PromptDto priority,
        (int Life, int Hand)[] before, int mode)
    {
        while (!game.LiveStack.IsEmpty)
        {
            Assert.Null(priority.ModeOptions);
            priority = await Answer(game, prompts, priority, new PassPriorityCommand());
        }
        for (var index = 0; index < before.Length; index++)
        {
            var (life, hand) = before[index];
            if (index == 1 || index == before.Length - 1)
            {
                if (mode == 0) life += 3;
                else hand++;
            }
            Assert.Equal((life, hand), (game.Seats[index].LifeTotal, game.Seats[index].Zones.Hand.Count));
        }
        Assert.Single(game.SaveSnapshot().Log, action => action.Command is ChooseModeCommand);
        return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }

    private static async Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto offer, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = offer.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
