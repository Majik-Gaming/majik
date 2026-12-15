using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class BlockingRestrictionReplayTests
{
    private const int Seed = 5992;

    [Fact]
    public async Task AThreeSeatBlockOfferReplaysAndDropsTheDefenderWhoConcedes()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var original = Position();
        var queue = Channel.CreateUnbounded<PromptDto>();
        using var subscription = original.SubscribePrompts(p => queue.Writer.TryWrite(p));
        await original.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var attacks = await Until(original, queue.Reader, p => p.AttackOptions is not null);
        var creatures = original.Alice.Zones.Battlefield.GetCards().ToDictionary(c => c.Name, c => c.InstanceId);
        var slither = creatures["Slither Blade"];
        var flyer = creatures["Welkin Tern"];
        var bears = creatures["Grizzly Bears"];
        await Submit(original, attacks, new DeclareAttackersCommand([new(slither, original.Bob.Id),
            new(flyer, original.Seats[2].Id), new(bears, original.Seats[2].Id)]));

        var bob = await Until(original, queue.Reader, p => p.BlockOptions is not null);
        Assert.Equal(original.Bob.Id, bob.PlayerId);
        Assert.Equal(slither, Assert.Single(bob.AttackerIds!));
        Assert.Empty(bob.BlockOptions!);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(original.SaveSnapshot()))!;

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var replayQueue = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            onFacadeCreated: f => f.SubscribePrompts(p => replayQueue.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        PromptDto replayBob;
        do
        {
            replayBob = await replayQueue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        } while (replayBob.BlockOptions is null);
        Assert.Equal(bob.AttackerIds, replayBob.AttackerIds);
        Assert.Empty(replayBob.BlockOptions!);
        Assert.Equal(Fingerprint(original), Fingerprint(replay));

        foreach (var (facade, prompts) in new[] { (original, queue.Reader), (replay, replayQueue.Reader) })
        {
            await facade.ConcedeAsync(facade.Bob.Id).WaitAsync(HangGuard.Bound);
            var carol = await Until(facade, prompts, p => p.BlockOptions is not null && p.PlayerId == facade.Seats[2].Id);
            Assert.Equal(new[] { flyer, bears }, carol.AttackerIds);
            var option = Assert.Single(carol.BlockOptions!);
            Assert.Equal(flyer, Assert.Single(option.AttackerIds));
            await Submit(facade, carol, new DeclareBlockersCommand([new(option.BlockerId, flyer)]));
            await Until(facade, prompts, p => facade.Game.Combat?.BlockingCreatures().Any() == true);
        }
        Assert.Equal(Fingerprint(original), Fingerprint(replay));
        Assert.Equal(original.Log.Actions.Select(CommandJson), replay.Log.Actions.Select(CommandJson));
    }

    private static GameFacade Position() => LiveTable.Create(
        new Seat(Battlefield: ["Slither Blade", "Welkin Tern", "Grizzly Bears"]),
        new Seat(Battlefield: ["Grizzly Bears"]),
        new Seat(Battlefield: ["Cloud Elemental"])).Facade;

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);

    private static string CommandJson(ActionLog.LoggedAction action) =>
        JsonSerializer.Serialize(action.Command, action.Command.GetType());

    private static async Task<PromptDto> Until(GameFacade game, ChannelReader<PromptDto> prompts, Func<PromptDto, bool> done)
    {
        while (true)
        {
            var prompt = await prompts.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            if (done(prompt)) return prompt;
            await Submit(game, prompt, SnapshotReplayTests.NextCommand(game, prompt));
        }
    }

    private static Task Submit(GameFacade game, PromptDto prompt, GameCommand command) =>
        game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
}
