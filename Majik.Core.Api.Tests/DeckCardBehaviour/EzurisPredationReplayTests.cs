using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class EzurisPredationReplayTests
{
    private const int Seed = 348921392;

    [Fact]
    public async Task AReplayAtThePairingChoiceKeepsTheEntrantsAndResolvesEachFightOnce()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var livePrompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => livePrompts.Writer.TryWrite(prompt));
        var spell = Assert.Single(live.Alice.Zones.Hand.GetCards());
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));

        var choice = await ReachPairing(live, livePrompts, spell);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var liveTokens = Beasts(live);
        Assert.Equal(2, liveTokens.Length);
        var wanted = live.Bob.Zones.Battlefield.CardsView.Single(card => card.Name == "Hill Giant");

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            facade => facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        PromptDto restored;
        do { restored = await Next(replayPrompts); } while (!IsPairing(restored));
        Assert.Equal(choice.PlayerId, restored.PlayerId);
        Assert.Equal(choice.Candidates!.Select(card => card.InstanceId), restored.Candidates!.Select(card => card.InstanceId));
        Assert.Equal(liveTokens, Beasts(replay));

        var liveResult = await ResolvePairing(live, livePrompts, choice, wanted.InstanceId);
        var replayResult = await ResolvePairing(replay, replayPrompts, restored, wanted.InstanceId);
        Assert.Equal(liveResult, replayResult);
    }

    private static GameFacade Position() => LiveTable.Create(
        new Seat(Hand: [EzurisPredationInAGameTests.Predation], Battlefield: Enumerable.Repeat("Forest", 8).ToArray()),
        new Seat(Battlefield: ["Grizzly Bears", "Hill Giant"])).Facade;

    private static async Task<PromptDto> ReachPairing(GameFacade game, Channel<PromptDto> queue, ICard spell)
    {
        for (var step = 0; step < 40; step++)
        {
            var prompt = await Next(queue);
            if (IsPairing(prompt)) return prompt;
            var action = prompt.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true
                ? LiveTable.Cast(spell)
                : prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : SnapshotReplayTests.NextCommand(game, prompt);
            await game.SubmitAsync(action with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        }
        throw new InvalidOperationException("The spell did not reach its pairing choice.");
    }

    private static bool IsPairing(PromptDto prompt) => prompt.ChoiceView is { Kind: "PickOne" }
        && prompt.ExpectedKinds.Contains(nameof(ChoiceCommand)) && prompt.Candidates?.Count == 2;

    private static async Task<string> ResolvePairing(GameFacade game, Channel<PromptDto> queue, PromptDto prompt, Guid choice)
    {
        var fights = new List<KeywordActionEvent>();
        game.EventBus.Subscribe<KeywordActionEvent>(fights.Add);
        await game.SubmitAsync(new ChoiceCommand(prompt.ChoiceView!.Kind, [choice]) { PlayerId = prompt.PlayerId })
            .WaitAsync(HangGuard.Bound);
        for (var step = 0; step < 16 && !game.LiveStack.IsEmpty; step++)
        {
            var next = await Next(queue);
            var answer = SnapshotReplayTests.NextCommand(game, next);
            await game.SubmitAsync(answer with { PlayerId = next.PlayerId }).WaitAsync(HangGuard.Bound);
        }
        Assert.True(game.LiveStack.IsEmpty);
        Assert.Equal(2, fights.Count);
        Assert.Equal(choice, fights[0].Objects[1].InstanceId);
        Assert.Equal(2, Beasts(game).Length);
        return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
    }

    private static Guid[] Beasts(GameFacade game) => game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>()
        .Where(card => card.IsToken).Select(card => card.InstanceId).ToArray();

    private static Task<PromptDto> Next(Channel<PromptDto> queue) => queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
}
