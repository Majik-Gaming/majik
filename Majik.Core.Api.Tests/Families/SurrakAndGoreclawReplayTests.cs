using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class SurrakAndGoreclawReplayTests
{
    private const int Seed = 9071;
    private const string Creature = "Ornithopter";

    [Fact]
    public async Task FourthSeatReplaysAnEntryWithTheSameOperandAndNoTargetPrompt()
    {
        static GameFacade Table() => LiveTable.Create(new Seat(), new Seat(), new Seat(),
            new Seat(Hand: [Creature], Battlefield: [SurrakAndGoreclawInAGameTests.CardName])).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Table();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var caster = live.Seats[3];
        var creature = caster.Zones.Hand.CardsView.Single(card => card.Name == Creature);
        await live.StartFullGameAsync(firstPlayerSlot: 3, maxTurns: 1, rng: new GameRandom(Seed));
        var prompt = await Next(prompts);
        while (live.LiveStack.Top is not TriggeredAbility)
        {
            var canCast = prompt.PlayerId == caster.Id && creature.Zone == ZoneType.Hand
                && live.CurrentPhase == StepStateType.PreCombatMain && prompt.ExpectedKinds.Contains(nameof(CastSpellCommand));
            prompt = await Answer(live, prompts, prompt, canCast ? new CastSpellCommand(creature.InstanceId, [], null, null)
                : SnapshotReplayTests.NextCommand(live, prompt));
        }

        var fired = Assert.IsType<TriggeredAbility>(live.LiveStack.Top);
        Assert.Same(creature, fired.TriggeringObject!.Card);
        Assert.Same(caster, fired.Controller);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Table,
            facade => facade.SubscribePrompts(next => replayPrompts.Writer.TryWrite(next))).WaitAsync(HangGuard.Bound);
        var restoredPrompt = await Next(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var newer)) restoredPrompt = newer;
        var restored = Assert.IsType<TriggeredAbility>(replay.LiveStack.Top);
        Assert.Equal(fired.SourceObject, restored.SourceObject);
        Assert.Equal(fired.TriggeringObject.Object, restored.TriggeringObject!.Object);
        Assert.Same(Entrant(replay), restored.TriggeringObject.Card);
        Assert.Same(replay.Seats[3], restored.Controller);

        await Finish(live, prompts, prompt);
        await Finish(replay, replayPrompts, restoredPrompt);
        Assert.Equal(StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount),
            StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount));
    }

    private static Permanent Entrant(GameFacade facade) => (Permanent)facade.Seats[3].Zones.Battlefield.CardsView
        .Single(card => card.Name == Creature);

    private static async Task Finish(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt)
    {
        var creature = Entrant(game);
        SurrakAndGoreclawInAGameTests.Expect(creature, 0, haste: false);
        while (game.LiveStack.Top is TriggeredAbility)
        {
            Assert.DoesNotContain(nameof(ChooseTargetsCommand), prompt.ExpectedKinds);
            prompt = await Answer(game, prompts, prompt, new PassPriorityCommand());
        }
        SurrakAndGoreclawInAGameTests.Expect(creature, 1, haste: true);
        Assert.True(creature.HasEffectiveKeyword("Trample"));
    }

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto prompt, GameCommand answer)
    {
        await game.SubmitAsync(answer with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
