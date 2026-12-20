using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SpineOfIshSahInAGameTests
{
    [Fact]
    public async Task ReplayKeepsTheLegalTargetsAndTheDepartedObjectThatTheReturnFiringNames()
    {
        const int seed = 349134117;
        static GameFacade Position() => LiveTable.Create(
            new Seat(Hand: [Spine], Battlefield: Enumerable.Repeat("Forest", 7).ToArray()),
            new Seat(Hand: ["Lightning Bolt"], Battlefield: ["Mountain"])).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        var source = FindSpine(live, ZoneType.Hand);
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var offer = await Next(prompts);
        while (offer.TargetsView is null)
        {
            var command = offer.LegalActions?.CastableCardIds.Contains(source.InstanceId) == true
                ? LiveTable.Cast(source)
                : offer.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : SnapshotReplayTests.NextCommand(live, offer);
            offer = await Answer(live, prompts, offer, command);
        }

        AssertTargetOffer(live, offer);
        var pending = Save(live);
        var departed = source.Ref;
        offer = await ReachReturn(live, prompts, offer);
        var (id, named) = ReturnFiring(live);
        Assert.Equal(departed, named);
        var stacked = Save(live);
        var expected = await Finish(live, prompts, offer);
        foreach (var (checkpoint, choosing) in new[] { (pending, true), (stacked, false) })
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var repeated = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(checkpoint, Position,
                facade => facade.SubscribePrompts(prompt => repeated.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
            var resumed = await Next(repeated);
            while (repeated.Reader.TryRead(out var later)) resumed = later;
            if (choosing)
            {
                AssertTargetOffer(replay, resumed);
                resumed = await ReachReturn(replay, repeated, resumed);
            }

            Assert.Equal((id, named), ReturnFiring(replay));
            Assert.Equal(expected, await Finish(replay, repeated, resumed));
        }
    }

    private static void AssertTargetOffer(GameFacade game, PromptDto offer)
    {
        Assert.Equal(game.Alice.Id, offer.PlayerId);
        Assert.Equal((1, 1), (offer.TargetsView!.MinTargets, offer.TargetsView.MaxTargets));
        var battlefield = game.Seats.SelectMany(seat => seat.Zones.Battlefield.CardsView).Select(card => card.InstanceId).ToArray();
        Assert.Contains(FindSpine(game, ZoneType.Battlefield).InstanceId, battlefield);
        Assert.Equivalent(battlefield, offer.Candidates!.Select(card => card.InstanceId), strict: true);
    }

    private static async Task<PromptDto> ReachReturn(GameFacade game, Channel<PromptDto> queue, PromptDto current)
    {
        var source = FindSpine(game, ZoneType.Battlefield);
        current = await Answer(game, queue, current, new ChooseTargetsCommand([source.InstanceId]));
        while (source.Zone != ZoneType.Graveyard || game.LiveStack.Top is not TriggeredAbility)
            current = await Answer(game, queue, current, new PassPriorityCommand());
        return current;
    }

    private static (Guid Id, ObjectRef? Departed) ReturnFiring(GameFacade game)
    {
        var card = FindSpine(game, ZoneType.Graveyard);
        var firing = Assert.IsType<TriggeredAbility>(game.LiveStack.Top);
        Assert.Same(card, firing.Source);
        Assert.Same(game.Alice, firing.Controller);
        Assert.Empty(firing.TargetRequests);
        return (firing.Id, firing.SourceObject);
    }

    private static async Task<string> Finish(GameFacade game, Channel<PromptDto> queue, PromptDto current)
    {
        while (!game.LiveStack.IsEmpty)
            current = await Answer(game, queue, current, new PassPriorityCommand());
        Assert.NotNull(FindSpine(game, ZoneType.Hand));
        return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }

    private static Card FindSpine(GameFacade game, ZoneType zone) =>
        Assert.IsAssignableFrom<Card>(Assert.Single(game.Alice.Zones.GetZone(zone).CardsView, card => card.Name == Spine));

    private static GameSnapshot Save(GameFacade game) =>
        JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;

    private static Task<PromptDto> Next(Channel<PromptDto> queue) =>
        queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> queue, PromptDto prompt, GameCommand command)
    {
        await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(queue);
    }
}
