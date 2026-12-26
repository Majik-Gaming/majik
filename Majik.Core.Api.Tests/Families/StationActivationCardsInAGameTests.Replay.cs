using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class StationActivationCardsInAGameTests
{
    [Fact]
    public async Task TheClientCanActivateThePrintedAbilityAndReplayItOnTheStack()
    {
        const int seed = 722;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        var ship = Find(live);
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var prompt = await Next(prompts);
        var ability = Assert.IsType<ActivatedAbility>(UnderSymbol(ship));
        while (prompt.LegalActions?.ActivatableAbilities.Any(a => a.AbilityId == ability.Id) != true)
            prompt = await Answer(live, prompts, prompt, SnapshotReplayTests.NextCommand(live, prompt));
        var offer = Assert.Single(prompt.LegalActions!.ActivatableAbilities, a => a.AbilityId == ability.Id);
        Assert.Equal(ship.InstanceId, offer.PermanentInstanceId);
        prompt = await Answer(live, prompts, prompt, new ActivateAbilityCommand(ship.InstanceId, offer.AbilityId));
        if (prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)))
            prompt = await Answer(live, prompts, prompt, new ChooseManaCommand([]));
        Assert.Equal(ability.Id, Assert.IsAssignableFrom<ActivatedAbility>(live.LiveStack.Top).ActivatedFromId);

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var restored = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            f => f.SubscribePrompts(p => restored.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var resumed = await Next(restored);
        while (restored.Reader.TryRead(out var later)) resumed = later;
        Assert.Equal(ability.Id, Assert.IsAssignableFrom<ActivatedAbility>(replay.LiveStack.Top).ActivatedFromId);
        Assert.Equal(await Finish(live, prompts, prompt), await Finish(replay, restored, resumed));

        static GameFacade Position()
        {
            var table = LiveTable.CreateWithRepository(EmbeddedCardRepository.Shared,
                [new Seat(Battlefield: ["Mountain", "Wastes", "Glorious Anthem", Crusher]), new Seat(), new Seat(), new Seat()]);
            using var scope = table.Facade.Game.EnterScope();
            Find(table.Facade).Counters.Add(CounterType.Charge, 8);
            return table.Facade;
        }

        static Permanent Find(GameFacade game) =>
            Assert.Single(game.Alice.Zones.Battlefield.CardsView.OfType<Permanent>(), card => card.Name == Crusher);

        static Task<PromptDto> Next(Channel<PromptDto> queue) => queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static async Task<PromptDto> Answer(GameFacade facade, Channel<PromptDto> queue, PromptDto at, GameCommand command)
        {
            await facade.SubmitAsync(command with { PlayerId = at.PlayerId }).WaitAsync(HangGuard.Bound);
            return await Next(queue);
        }

        static async Task<string> Finish(GameFacade facade, Channel<PromptDto> queue, PromptDto at)
        {
            while (facade.LiveStack.Count > 0)
                at = await Answer(facade, queue, at, new PassPriorityCommand());
            Assert.Equal(4, Find(facade).GetEffectivePower());
            return StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount, includeStackIdentity: true);
        }
    }
}
