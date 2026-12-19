using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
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

    private static GameFacade Position()
    {
        var facade = LiveTable.Create(new Seat(), new Seat(), new Seat()).Facade;
        var effect = new EffectDef.Modal(1, 1, Seq.Of(
            new ModeDef("Gain 3 life.", default, new EffectDef.GainLife(new QuantityDef.Fixed(3))),
            new ModeDef("Draw a card.", default, new EffectDef.Draw(new QuantityDef.Fixed(1)))));
        var frame = new TriggeredAbilityDef(new TriggerDef.DiesSelf(), effect);
        var source = (Permanent)DefinitionBuild.Build(CardDefinition.Enchantment(Source, "{1}").WithAbility(frame).Build(), facade.Alice);
        var trigger = Assert.Single(source.Abilities.OfType<TriggeredAbility>());
        source.AddAbility(new ActivatedAbility(source, facade.Alice, effects: [Fx.Inline("Queue twice with a control change", () =>
        {
            facade.Triggers.EnqueuePending(trigger);
            facade.Game.Services.Effects.Register(ControlEffects.Gain(source, facade.Bob));
            facade.Triggers.EnqueuePending(trigger);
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
