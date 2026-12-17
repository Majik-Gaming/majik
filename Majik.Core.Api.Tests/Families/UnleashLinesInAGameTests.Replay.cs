using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class UnleashLinesInAGameTests
{
    [Fact]
    public async Task ABlockerOfferAndItsRefusalReplayFromTheSamePosition()
    {
        const int seed = 6453;
        using var original = Position();
        var queue = Channel.CreateUnbounded<PromptDto>();
        using var sub = original.SubscribePrompts(p => queue.Writer.TryWrite(p));
        await original.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var attack = Assert.Single(original.Alice.Zones.Battlefield.GetCards());
        var blockers = original.Bob.Zones.Battlefield.GetCards().ToDictionary(c => c.Name, c => c.InstanceId);
        var originalOffer = await UntilBlocks(original, queue.Reader, attack.InstanceId);

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(original.SaveSnapshot()))!;
        var replayQueue = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            f => f.SubscribePrompts(p => replayQueue.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        PromptDto replayOffer;
        do
        {
            replayOffer = await replayQueue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        } while (replayOffer.BlockOptions is null);
        Assert.Equal(Fingerprint(original), Fingerprint(replay));

        foreach (var (facade, offer, prompts) in new[]
        {
            (original, originalOffer, queue.Reader),
            (replay, replayOffer, replayQueue.Reader),
        })
        {
            Assert.Equal(originalOffer.PlayerId, offer.PlayerId);
            Assert.Equal(attack.InstanceId, Assert.Single(offer.AttackerIds!));
            var allowed = Assert.Single(offer.BlockOptions!);
            Assert.Equal(blockers["Grizzly Bears"], allowed.BlockerId);
            await Assert.ThrowsAsync<InvalidOperationException>(() => Submit(facade, offer,
                new DeclareBlockersCommand([new(blockers[Cackler], attack.InstanceId)])));
            await Submit(facade, offer, new DeclareBlockersCommand([new(allowed.BlockerId, attack.InstanceId)]));
            await prompts.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            Assert.Equal(allowed.BlockerId, Assert.Single(facade.Game.Combat!.BlockingCreatures()).InstanceId);
        }
        Assert.Equal(Fingerprint(original), Fingerprint(replay));

        static GameFacade Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var table = LiveTable.Create(new Seat(Battlefield: ["Grizzly Bears"]),
                new Seat(Battlefield: [Cackler, "Grizzly Bears"]), new Seat());
            var cackler = (Permanent)table.In(table.Bob, ZoneType.Battlefield, Cackler);
            CountersService.Add(cackler, CounterType.PlusOnePlusOne);
            return table.Facade;
        }
    }

    private static async Task<PromptDto> UntilBlocks(GameFacade game, ChannelReader<PromptDto> prompts, Guid attacker)
    {
        while (true)
        {
            var prompt = await prompts.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            if (prompt.BlockOptions is not null) return prompt;
            await Submit(game, prompt, prompt.AttackOptions is not null
                ? new DeclareAttackersCommand([new(attacker, game.Bob.Id)])
                : SnapshotReplayTests.NextCommand(game, prompt));
        }
    }

    private static Task Submit(GameFacade game, PromptDto prompt, GameCommand command) =>
        game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
}
