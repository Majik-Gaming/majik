using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class PaidAttackCombatInAGameTests
{
    private const int ReplaySeed = 349386449;

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task TheStackedFiringAndTheManaPromptReplayTheSameCombatSchedule(bool saveAtPayment, bool cancel)
    {
        using var live = CombatPosition();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var liveSteps = new List<StepStartedEvent>();
        live.EventBus.Subscribe<StepStartedEvent>(liveSteps.Add);
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(ReplaySeed));

        var offer = await ReadPrompt(prompts.Reader);
        while (live.CurrentPhase != StepStateType.DeclareAttackers || live.LiveStack.Count != 1)
        {
            await Submit(live, offer);
            offer = await ReadPrompt(prompts.Reader);
        }
        var firing = ReadFiring(live);
        if (saveAtPayment)
        {
            while (offer.ManaPayment is null)
            {
                await Submit(live, offer);
                offer = await ReadPrompt(prompts.Reader);
            }
        }

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        var replaySteps = new List<StepStartedEvent>();
        using var replay = await GameFacade.FromSnapshot(snapshot, CombatPosition, facade =>
        {
            facade.EventBus.Subscribe<StepStartedEvent>(replaySteps.Add);
            facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt));
        }).WaitAsync(HangGuard.Bound);
        var restored = await ReadPrompt(replayPrompts.Reader);
        while (replayPrompts.Reader.TryRead(out var next)) restored = next;
        Assert.Equal(offer.ExpectedKinds, restored.ExpectedKinds);
        Assert.Equal(offer.PlayerId, restored.PlayerId);
        if (!saveAtPayment) Assert.Equal(firing, ReadFiring(replay));
        else Assert.NotNull(restored.ManaPayment);

        await ReachMain(live, prompts.Reader, offer, cancel);
        await ReachMain(replay, replayPrompts.Reader, restored, cancel);

        Assert.Equal(liveSteps.Select(step => step.StepType), replaySteps.Select(step => step.StepType));
        AssertCombatSchedule(replaySteps, cancel ? 1 : 2);
        Assert.Equal(cancel ? 15 : 10, replay.Bob.LifeTotal);
        Assert.Equal(cancel ? 0 : 7, replay.Alice.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Count(card => card.Name == "Mountain" && card.IsTapped));
        Assert.Equal(StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount),
            StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount));
    }

    private static async Task ReachMain(GameFacade game, ChannelReader<PromptDto> prompts, PromptDto offer, bool cancel)
    {
        while (game.CurrentPhase != StepStateType.PostCombatMain)
        {
            await Submit(game, offer, cancel);
            offer = await ReadPrompt(prompts);
        }
    }

    private static Task Submit(GameFacade game, PromptDto offer, bool cancel = false)
    {
        GameCommand answer = offer.ManaPayment is not null ? cancel ? new CancelCastCommand() : new ChooseManaCommand([])
            : offer.ExpectedKinds.Contains(nameof(ChooseYesNoCommand)) ? new ChooseYesNoCommand(true)
            : SnapshotReplayTests.NextCommand(game, offer);
        return game.SubmitAsync(answer with { PlayerId = offer.PlayerId }).WaitAsync(HangGuard.Bound);
    }

    private static (Guid Id, ObjectRef? Source, Guid Controller) ReadFiring(GameFacade game)
    {
        var firing = Assert.Single(game.LiveStack.GetAll().OfType<TriggeredAbility>());
        return (firing.Id, firing.SourceObject, firing.Controller.Id);
    }

    private static Task<PromptDto> ReadPrompt(ChannelReader<PromptDto> prompts) =>
        prompts.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static GameFacade CombatPosition()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(ReplaySeed));
        return LiveTable.Create(new Seat(Battlefield: [Charger, .. Enumerable.Repeat("Mountain", 7)]), new Seat()).Facade;
    }
}
