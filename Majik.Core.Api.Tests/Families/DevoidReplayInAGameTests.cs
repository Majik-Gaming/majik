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

public sealed class DevoidReplayInAGameTests
{
    private const int Seed = 114;

    [Fact]
    public async Task ProtectionAllowsTheDevoidBlockerAfterSaveAndReplay()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var original = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = original.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await original.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var attackers = await Until(original, prompts.Reader, prompt => prompt.AttackOptions is not null);
        var knight = Named(original.Alice, "Silver Knight");
        var bear = Named(original.Alice, "Grizzly Bears");
        await Submit(original, attackers, new DeclareAttackersCommand(
            [new(knight, original.Bob.Id), new(bear, original.Seats[2].Id)]));

        var blocks = await Until(original, prompts.Reader, prompt => prompt.BlockOptions is not null);
        Assert.Equal(original.Bob.Id, blocks.PlayerId);
        Assert.Equal(Named(original.Bob, "Vestige of Emrakul"), Assert.Single(blocks.BlockOptions!).BlockerId);

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(original.SaveSnapshot()))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            onFacadeCreated: facade => facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt)))
            .WaitAsync(HangGuard.Bound);
        var replayBlocks = await replayPrompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (replayBlocks.BlockOptions is null)
            replayBlocks = await replayPrompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        Assert.Equal(blocks.PlayerId, replayBlocks.PlayerId);
        Assert.Equal(Named(replay.Bob, "Vestige of Emrakul"), Assert.Single(replayBlocks.BlockOptions!).BlockerId);
        Assert.Equal(Fingerprint(original), Fingerprint(replay));

        foreach (var (game, queue) in new[] { (original, prompts.Reader), (replay, replayPrompts.Reader) })
        {
            await game.ConcedeAsync(game.Bob.Id).WaitAsync(HangGuard.Bound);
            var next = await Until(game, queue, prompt => prompt.BlockOptions is not null && prompt.PlayerId == game.Seats[2].Id);
            Assert.Equal(bear, Assert.Single(next.AttackerIds!));
        }
        Assert.Equal(Fingerprint(original), Fingerprint(replay));
    }

    private static GameFacade Position() => LiveTable.Create(
        new Seat(Battlefield: ["Silver Knight", "Grizzly Bears"]),
        new Seat(Battlefield: ["Vestige of Emrakul", "Hill Giant"]),
        new Seat(Battlefield: ["Grizzly Bears"]),
        new Seat()).Facade;

    private static Guid Named(Majik.Core.Players.Player player, string name) =>
        player.Zones.Battlefield.GetCards().Single(card => card.Name == name).InstanceId;

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);

    private static async Task<PromptDto> Until(GameFacade game, ChannelReader<PromptDto> queue, Func<PromptDto, bool> done)
    {
        while (true)
        {
            var prompt = await queue.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            if (done(prompt)) return prompt;
            await Submit(game, prompt, SnapshotReplayTests.NextCommand(game, prompt));
        }
    }

    private static Task Submit(GameFacade game, PromptDto prompt, GameCommand command) =>
        game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
}
