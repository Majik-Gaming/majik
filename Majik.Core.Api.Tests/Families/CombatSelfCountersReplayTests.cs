using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class CombatSelfCountersReplayTests
{
    private const int Seed = 6488;
    private const string Blademaster = "Markov Blademaster";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SaveDuringFirstStrikeReplaysTheSameFiringAndBothPlacements(bool heldReplacement)
    {
        using var live = Position(heldReplacement);
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));

        var offer = await Next(prompts.Reader);
        while (heldReplacement ? offer.ModeOptions is null
            : live.CurrentPhase != StepStateType.CombatDamage || live.LiveStack.Top is not TriggeredAbility)
        {
            var command = offer.AttackOptions is null ? SnapshotReplayTests.NextCommand(live, offer)
                : new DeclareAttackersCommand([new(Bearer(live).InstanceId, live.Bob.Id)]);
            await live.SubmitAsync(command with { PlayerId = offer.PlayerId }).WaitAsync(HangGuard.Bound);
            offer = await Next(prompts.Reader);
        }

        var trigger = Assert.IsType<TriggeredAbility>(heldReplacement ? live.LiveStack.CurrentlyResolving : live.LiveStack.Top);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, () => Position(heldReplacement),
            f => f.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restoredOffer = await Next(replayPrompts.Reader);
        while (replayPrompts.Reader.TryRead(out var newer)) restoredOffer = newer;
        var restored = Assert.IsType<TriggeredAbility>(heldReplacement ? replay.LiveStack.CurrentlyResolving : replay.LiveStack.Top);
        (restored.Id, restored.SourceObject, restored.Controller.Id, replay.LiveStack.TopEntryId)
            .Should().Be((trigger.Id, trigger.SourceObject, trigger.Controller.Id, live.LiveStack.TopEntryId));
        restoredOffer.ExpectedKinds.Should().Equal(offer.ExpectedKinds);
        restoredOffer.ModeOptions.Should().BeEquivalentTo(offer.ModeOptions, options => options.WithStrictOrdering());
        await Finish(live, prompts.Reader, offer, heldReplacement);
        await Finish(replay, replayPrompts.Reader, restoredOffer, heldReplacement);
        StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount)
            .Should().Be(StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount));
    }

    private static async Task Finish(GameFacade game, ChannelReader<PromptDto> prompts, PromptDto offer, bool replacements)
    {
        Bearer(game).Counters.Count(CounterType.PlusOnePlusOne).Should().Be(0);
        while (game.CurrentPhase == StepStateType.CombatDamage)
        {
            offer.ExpectedKinds.Should().NotContain(nameof(ChooseTargetsCommand));
            GameCommand command = offer.ModeOptions is null ? new PassPriorityCommand() : new ChooseModeCommand(0);
            await game.SubmitAsync(command with { PlayerId = offer.PlayerId }).WaitAsync(HangGuard.Bound);
            offer = await Next(prompts);
        }
        Bearer(game).Counters.Count(CounterType.PlusOnePlusOne).Should().Be(replacements ? 8 : 2);
        game.Bob.LifeTotal.Should().Be(replacements ? 14 : 17);
    }

    private static Task<PromptDto> Next(ChannelReader<PromptDto> prompts) =>
        prompts.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static Permanent Bearer(GameFacade game) => game.Alice.Zones.Battlefield.CardsView
        .OfType<Permanent>().Single(card => card.Name == Blademaster);

    private static GameFacade Position(bool replacements)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        string[] battlefield = replacements ? [Blademaster, "Hardened Scales", "Doubling Season"] : [Blademaster];
        return LiveTable.Create(new Seat(Battlefield: battlefield), new Seat()).Facade;
    }
}
