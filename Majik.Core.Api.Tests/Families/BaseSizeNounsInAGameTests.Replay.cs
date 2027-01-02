using System.Text.Json;
using System.Threading.Channels;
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

public sealed partial class BaseSizeNounsInAGameTests
{
    [Fact]
    public async Task SavingDuringACopyChoiceLetsEachBranchUseItsOwnBaseSize()
    {
        const int seed = 904;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var livePrompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => livePrompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed)).WaitAsync(HangGuard.Bound);
        var clone = Of(live.Alice.Zones.Hand.CardsView, "Clone");
        var prompt = await Next(livePrompts);
        while (prompt.Label?.Contains("enter as a copy", StringComparison.Ordinal) != true)
        {
            prompt = await Answer(live, livePrompts, prompt,
                prompt.LegalActions?.CastableCardIds.Contains(clone.InstanceId) == true
                    ? LiveTable.Cast(clone) : NextCommand(live, prompt));
        }

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var replayed = await Restore("Llanowar Elves", 1);
        Assert.Equal(await Choose(live, livePrompts, prompt, "Llanowar Elves", 1), replayed);
        await Restore("Hill Giant", 0);
        Assert.Equal(1, Count(Of(live.Alice.Zones.Battlefield.CardsView, "Bess, Soul Nourisher")));

        async Task<string> Restore(string copy, int counters)
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var prompts = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(saved, Position,
                game => game.SubscribePrompts(next => prompts.Writer.TryWrite(next))).WaitAsync(HangGuard.Bound);
            var restored = await Next(prompts);
            while (prompts.Reader.TryRead(out var queued)) restored = queued;
            Assert.Equal(prompt.ExpectedKinds, restored.ExpectedKinds);
            return await Choose(replay, prompts, restored, copy, counters);
        }

        static async Task<string> Choose(GameFacade game, Channel<PromptDto> prompts, PromptDto offer, string copy, int counters)
        {
            var selected = Of(game.Bob.Zones.Battlefield.CardsView, copy);
            var next = await Answer(game, prompts, offer, new ChoiceCommand(offer.ChoiceView!.Kind, [selected.InstanceId]));
            while (!game.LiveStack.IsEmpty)
                next = await Answer(game, prompts, next, NextCommand(game, next));
            var bess = Of(game.Alice.Zones.Battlefield.CardsView, "Bess, Soul Nourisher");
            Assert.Equal(counters, Count(bess));
            var entrant = Of(game.Alice.Zones.Battlefield.CardsView, "Clone");
            Assert.Equal(StaticBonusProof.Stats(selected), StaticBonusProof.Stats(entrant));
            return StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
        }
    }

    private static GameFacade Position() => LiveTable.Create(
        new Seat(Hand: ["Clone"], Battlefield: ["Bess, Soul Nourisher", "Island", "Island", "Island", "Island"]),
        new Seat(Battlefield: ["Llanowar Elves", "Hill Giant"])).Facade;

    private static Permanent Of(IEnumerable<ICard> cards, string name) => cards.OfType<Permanent>().Single(card => card.Name == name);

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static GameCommand NextCommand(GameFacade game, PromptDto prompt) =>
        prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand))
            ? new ChooseManaCommand([]) : SnapshotReplayTests.NextCommand(game, prompt);

    private static async Task<PromptDto> Answer(GameFacade game, Channel<PromptDto> prompts, PromptDto offer, GameCommand answer)
    {
        await game.SubmitAsync(answer with { PlayerId = offer.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }
}
