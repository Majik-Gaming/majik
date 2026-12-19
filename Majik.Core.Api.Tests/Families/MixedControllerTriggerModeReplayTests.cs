using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Primitives;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class MixedControllerTriggerModeReplayTests
{
    private const int Seed = 6659;
    private const string Source = "Fixture Mixed Control";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReplayKeepsTheActivePlayersFiringBelowTheEarlierEnqueuedFiring(bool bothAnnounced)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 1, maxTurns: 1, rng: new GameRandom(Seed));

        var source = Assert.Single(live.Alice.Zones.Battlefield.GetCards(), card => card.Name == Source);
        var activation = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        var prompt = await Next(prompts);
        while (prompt.PlayerId != live.Alice.Id || !prompt.ExpectedKinds.Contains(nameof(ActivateAbilityCommand)))
            prompt = await Answer(live, prompts, prompt, SnapshotReplayTests.NextCommand(live, prompt));
        prompt = await Answer(live, prompts, prompt, new ActivateAbilityCommand(source.InstanceId, activation.Id));
        while (prompt.ModeOptions is null)
            prompt = await Answer(live, prompts, prompt, SnapshotReplayTests.NextCommand(live, prompt));
        Assert.Equal(live.Bob.Id, prompt.PlayerId);
        Assert.True(live.LiveStack.IsEmpty);

        var aliceChoice = await Answer(live, prompts, prompt, new ChooseModeCommand(1));
        Assert.Equal(live.Alice.Id, aliceChoice.PlayerId);
        Assert.NotNull(aliceChoice.ModeOptions);
        Assert.Equal((live.Bob.Id, 1), ChoiceOf(live, 0));
        var before = (live.Alice.LifeTotal, live.Bob.Zones.Hand.Count);
        var checkpoint = bothAnnounced
            ? await Answer(live, prompts, aliceChoice, new ChooseModeCommand(0))
            : aliceChoice;
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var ready = bothAnnounced ? checkpoint : await Answer(live, prompts, checkpoint, new ChooseModeCommand(0));
        Assert.Equal((live.Alice.Id, 0), ChoiceOf(live, 1));
        var stackIds = live.LiveStack.GetEntryIds();
        var expected = await Resolve(live, prompts, ready, before);

        using var again = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var replayed = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            f => f.SubscribePrompts(p => replayed.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayed);
        while (replayed.Reader.TryRead(out var later)) restored = later;
        Assert.Equal(checkpoint.PlayerId, restored.PlayerId);
        Assert.Equal(checkpoint.ExpectedKinds, restored.ExpectedKinds);
        Assert.Equal(checkpoint.ModeOptions, restored.ModeOptions);
        Assert.Equal((replay.Bob.Id, 1), ChoiceOf(replay, 0));
        var replayReady = bothAnnounced ? restored : await Answer(replay, replayed, restored, new ChooseModeCommand(0));
        Assert.Equal((replay.Alice.Id, 0), ChoiceOf(replay, 1));
        Assert.Equal(stackIds, replay.LiveStack.GetEntryIds());
        Assert.Equal(expected, await Resolve(replay, replayed, replayReady, before));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ReplayKeepsTheChosenOrderOfIndividualFirings(bool bounce, bool reverse)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        GameFacade Setup() => Position(bounce, twiceForBob: !bounce);
        using var live = Setup();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 1, maxTurns: 1, rng: new GameRandom(Seed));
        var source = SourceOn(live, bob: false);
        var departed = source.Ref;
        var activation = Assert.Single(source.Abilities.OfType<ActivatedAbility>());
        var offer = await Next(prompts);
        while (offer.PlayerId != live.Alice.Id || !offer.ExpectedKinds.Contains(nameof(ActivateAbilityCommand)))
            offer = await Answer(live, prompts, offer, SnapshotReplayTests.NextCommand(live, offer));
        offer = await Answer(live, prompts, offer, new ActivateAbilityCommand(source.InstanceId, activation.Id));
        while (offer.TriggerOptions is null)
            offer = await Answer(live, prompts, offer, SnapshotReplayTests.NextCommand(live, offer));

        Assert.Equal(bounce ? live.Alice.Id : live.Bob.Id, offer.PlayerId);
        var options = offer.TriggerOptions.Select(option => option.TriggerId).ToArray();
        Assert.Equal(2, options.Distinct().Count());
        var ordered = reverse ? options.Reverse().ToArray() : options;
        var ready = await Answer(live, prompts, offer, new OrderTriggersCommand(ordered));
        int[] modes = bounce ? [0, 1] : reverse ? [0, 1, 0] : [1, 0, 0];
        foreach (var mode in modes)
        {
            Assert.NotNull(ready.ModeOptions);
            ready = await Answer(live, prompts, ready, new ChooseModeCommand(mode));
        }

        Assert.Contains(nameof(PassPriorityCommand), ready.ExpectedKinds);
        var stacked = StackFirings(live);
        Assert.Equal(modes, stacked.Select(entry => entry.Mode));
        if (bounce)
        {
            Assert.NotEqual(departed, source.Ref);
            Assert.Equal(reverse ? new[] { source.Ref, departed } : [departed, source.Ref],
                stacked.Select(entry => Assert.IsType<ObjectRef>(entry.Source)));
        }
        else
        {
            Assert.Equal(new[] { live.Bob.Id, live.Bob.Id, live.Alice.Id }, stacked.Select(entry => entry.Controller));
        }
        var before = Outcome(live, bounce);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var expected = await ResolveCases(live, prompts, ready, before, bounce, reverse);

        using var again = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var replayed = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Setup,
            f => f.SubscribePrompts(p => replayed.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayed);
        while (replayed.Reader.TryRead(out var later)) restored = later;
        Assert.Equal(ready.PlayerId, restored.PlayerId);
        Assert.Equal(ready.ExpectedKinds, restored.ExpectedKinds);
        Assert.Equal(stacked, StackFirings(replay));
        Assert.Equal(ordered, stacked.Take(2).Select(entry => entry.Entry));
        var bindings = Assert.Single(saved.Log, entry => entry.Command is OrderTriggersCommand).TriggerEntries!;
        Assert.Single(bindings.Select(entry => entry.Source).Distinct());
        Assert.Single(bindings.Select(entry => entry.CreationSlot).Distinct());
        Assert.Equal(new int?[] { bounce ? 0 : 1, bounce ? 0 : 1 }, bindings.Select(entry => entry.ControllerSeat));
        if (bounce)
            Assert.Equal(stacked.Take(2).Select(entry => entry.Source!.Value.Incarnation), bindings.Select(entry => entry.Incarnation!.Value));
        else
            Assert.Equal(reverse ? new[] { 1, 0 } : [0, 1], bindings.Select(entry => entry.Occurrence));
        Assert.Equal(expected, await ResolveCases(replay, replayed, restored, before, bounce, reverse));
    }

    private static (Guid Entry, Guid Controller, ObjectRef? Source, int Mode)[] StackFirings(GameFacade game) =>
        game.LiveStack.GetAll().Cast<TriggeredAbility>().Zip(game.LiveStack.GetEntryIds())
            .Select(entry => (entry.Second, entry.First.Controller.Id, entry.First.SourceObjectOf(entry.Second),
                Assert.Single(entry.First.ModeOfEntry(entry.Second)!.Value.Choice))).ToArray();

    private static Permanent SourceOn(GameFacade game, bool bob) =>
        Assert.IsAssignableFrom<Permanent>(Assert.Single(
            (bob ? game.Bob : game.Alice).Zones.Battlefield.GetCards(), card => card.Name == Source));

    private static (int AliceLife, int BobLife, int AliceHand, int BobHand, int Counters) Outcome(GameFacade game, bool bounce) =>
        (game.Alice.LifeTotal, game.Bob.LifeTotal, game.Alice.Zones.Hand.Count, game.Bob.Zones.Hand.Count,
            SourceOn(game, bob: !bounce).Counters.Count(CounterType.PlusOnePlusOne));

    private static async Task<string> ResolveCases(GameFacade game, Channel<PromptDto> prompts, PromptDto ready,
        (int AliceLife, int BobLife, int AliceHand, int BobHand, int Counters) before, bool bounce, bool reverse)
    {
        while (!game.LiveStack.IsEmpty)
        {
            Assert.Null(ready.ModeOptions);
            ready = await Answer(game, prompts, ready, new PassPriorityCommand());
        }
        Assert.Equal(bounce
            ? (before.AliceLife, before.BobLife, before.AliceHand + 1, before.BobHand, reverse ? 1 : 0)
            : (before.AliceLife + 3, before.BobLife + 3, before.AliceHand, before.BobHand + 1, before.Counters),
            Outcome(game, bounce));
        return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }

    private static GameFacade Position() => Position(bounce: false, twiceForBob: false);

    private static GameFacade Position(bool bounce, bool twiceForBob)
    {
        var facade = LiveTable.Create(new Seat(), new Seat(), new Seat()).Facade;
        var effect = new EffectDef.Modal(1, 1, Seq.Of(
            bounce
                ? new ModeDef("Put a +1/+1 counter on this creature.", default,
                    new EffectDef.PutCounters(new Affected.ThisObject(), CounterType.PlusOnePlusOne, 1))
                : new ModeDef("Gain 3 life.", default, new EffectDef.GainLife(new QuantityDef.Fixed(3))),
            new ModeDef("Draw a card.", default, new EffectDef.Draw(new QuantityDef.Fixed(1)))));
        var frame = new TriggeredAbilityDef(new TriggerDef.DiesSelf(), effect);
        var definition = bounce ? CardDefinition.Creature(Source, "{1}", 2, 2) : CardDefinition.Enchantment(Source, "{1}");
        var source = (Permanent)DefinitionBuild.Build(definition.WithAbility(frame).Build(), facade.Alice);
        var trigger = Assert.Single(source.Abilities.OfType<TriggeredAbility>());
        source.AddAbility(new ActivatedAbility(source, facade.Alice, effects: [Fx.Inline("Queue individual trigger firings", () =>
        {
            facade.Triggers.EnqueuePending(trigger);
            if (bounce)
            {
                facade.Game.Services.Zones.MoveCard(source, ZoneType.Battlefield, ZoneType.Hand, facade.Alice);
                facade.Game.Services.Zones.MoveCard(source, ZoneType.Hand, ZoneType.Battlefield, facade.Alice);
            }
            else facade.Game.Services.Effects.Register(ControlEffects.Gain(source, facade.Bob));
            facade.Triggers.EnqueuePending(trigger);
            if (twiceForBob) facade.Triggers.EnqueuePending(trigger);
        })]));
        facade.Game.Place(facade.Alice, source, ZoneType.Battlefield);
        return facade;
    }

    private static (Guid Controller, int Mode) ChoiceOf(GameFacade game, int index)
    {
        var trigger = Assert.IsType<TriggeredAbility>(game.LiveStack.GetAll()[index]);
        var entryId = game.LiveStack.GetEntryIds()[index];
        return (trigger.Controller.Id, Assert.Single(trigger.ModeOfEntry(entryId)!.Value.Choice));
    }

    private static async Task<string> Resolve(GameFacade game, Channel<PromptDto> prompts, PromptDto ready, (int Life, int Hand) before)
    {
        while (!game.LiveStack.IsEmpty)
        {
            Assert.Null(ready.ModeOptions);
            ready = await Answer(game, prompts, ready, new PassPriorityCommand());
        }
        Assert.Equal(before.Life + 3, game.Alice.LifeTotal);
        Assert.Equal(before.Hand + 1, game.Bob.Zones.Hand.Count);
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
