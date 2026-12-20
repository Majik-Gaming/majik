using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class TargetlessTriggerModeReplayTests
{
    private const int Seed = 6586;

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

    private static GameFacade Position()
    {
        var facade = LiveTable.Create(new Seat(), new Seat(), new Seat(), new Seat()).Facade;
        var controller = facade.Seats[3];
        var mode = new EffectDef.Modal(1, 1, Seq.Of(
            new ModeDef("Gain 3 life.", default, new EffectDef.GainLife(new QuantityDef.Fixed(3))),
            new ModeDef("Draw a card.", default, new EffectDef.Draw(new QuantityDef.Fixed(1)))));
        var frame = new TriggeredAbilityDef(new TriggerDef.YourStep(StepStateType.Upkeep), mode);
        var source = DefinitionBuild.Build(CardDefinition.Enchantment("Fixture Choice", "{1}").WithAbility(frame).Build(), controller);
        facade.Game.Place(controller, source, ZoneType.Battlefield);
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

    private static async Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        await prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto offer, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = offer.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
