using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class BlockChangeReplayTests
{
    private const int Seed = 7560;

    /// <summary>A save with one firing for each blocker, and one that counts the blockers, still on the stack.</summary>
    [Fact]
    public async Task ASaveWithTheBlockAbilitiesOnTheStackReplaysToTheSameGame()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var original = Position();
        var queue = Channel.CreateUnbounded<PromptDto>();
        using var subscription = original.SubscribePrompts(p => queue.Writer.TryWrite(p));
        await original.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var attacks = await Until(original, queue.Reader, p => p.AttackOptions is not null);
        var sower = Named(original.Alice, "Gloom Sower")[0];
        var berserker = Named(original.Alice, "Elvish Berserker")[0];
        await Submit(original, attacks, new DeclareAttackersCommand([new(sower.InstanceId, original.Bob.Id), new(berserker.InstanceId, original.Bob.Id)]));
        var blocks = await Until(original, queue.Reader, p => p.BlockOptions is not null);
        var bears = Named(original.Bob, "Grizzly Bears");
        await Submit(original, blocks, new DeclareBlockersCommand([new(bears[0].InstanceId, sower.InstanceId),
            new(bears[1].InstanceId, sower.InstanceId), new(bears[2].InstanceId, berserker.InstanceId)]));
        var waiting = await Until(original, queue.Reader, _ => original.LiveStack.GetAll().OfType<TriggeredAbility>().Any());
        Assert.Equal(3, original.LiveStack.GetAll().OfType<TriggeredAbility>().Count());
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(original.SaveSnapshot()))!;

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var replayQueue = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            onFacadeCreated: f => f.SubscribePrompts(p => replayQueue.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var next = await replayQueue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (replayQueue.Reader.TryRead(out var newer)) next = newer;
        Assert.Equal(waiting.PlayerId, next.PlayerId);
        Assert.Equal(Fingerprint(original), Fingerprint(replay));

        foreach (var (facade, prompts, prompt) in new[] { (original, queue.Reader, waiting), (replay, replayQueue.Reader, next) })
        {
            await Submit(facade, prompt, new PassPriorityCommand());
            await Until(facade, prompts, _ => facade.LiveStack.IsEmpty);
            Assert.Equal((24, 16), (facade.Alice.LifeTotal, facade.Bob.LifeTotal));
            Assert.Equal(2, Named(facade.Alice, "Elvish Berserker")[0].GetEffectivePower());
        }
        Assert.Equal(Fingerprint(original), Fingerprint(replay));
    }

    private static GameFacade Position() => LiveTable.Create(
        new Seat(Battlefield: ["Gloom Sower", "Elvish Berserker"]),
        new Seat(Battlefield: ["Grizzly Bears", "Grizzly Bears", "Grizzly Bears"])).Facade;

    private static Permanent[] Named(Majik.Core.Players.Player player, string name) =>
        [.. player.Zones.Battlefield.GetCards().Where(card => card.Name == name).Cast<Permanent>()];

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);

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
