using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class ReleasedKeywordListsReplayTests
{
    [Fact]
    public async Task ForkAndReplayReadCountedToughnessWhileABlockIsBeingChosen()
    {
        const int seed = 1239;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var attack = await Until(live, prompts.Reader, prompt => prompt.AttackOptions is not null);
        var drake = Named(live.Alice, "Wind Drake");
        await Submit(live, attack, new DeclareAttackersCommand([new(drake.InstanceId, live.Bob.Id)]));
        var block = await Until(live, prompts.Reader, prompt => prompt.BlockOptions is not null);
        var kami = Named(live.Bob, "Traproot Kami");
        Assert.Equal(kami.InstanceId, Assert.Single(block.BlockOptions!).BlockerId);
        Assert.Equal(3, kami.GetEffectiveToughness());

        var game = live.Game;
        var fork = SandboxGame.From(live.Seats, new GameRandom(seed), _ => new ScriptedAgent { PlainAnswers = true },
            live.LiveStack, game.Services.TurnState, game.Services.Cards);
        Assert.True(fork.State.IsComplete);
        using (fork.Driver.Open())
        {
            var cloned = (Permanent)fork.State.CardMap[kami.InstanceId];
            var forest = Named(live.Seats[3], "Forest");
            Assert.Equal(3, cloned.GetEffectiveToughness());
            fork.Game.Services.Zones.MoveCardTo(fork.State.CardMap[forest.InstanceId], ZoneType.Exile);
            Assert.Equal(2, cloned.GetEffectiveToughness());
        }
        Assert.Equal(3, kami.GetEffectiveToughness());

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(snapshot, Position,
            facade => facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var replayBlock = await replayPrompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (replayPrompts.Reader.TryRead(out var more)) replayBlock = more;
        Assert.Equal(kami.InstanceId, Assert.Single(replayBlock.BlockOptions!).BlockerId);
        Assert.Equal(Fingerprint(live), Fingerprint(replay));

        foreach (var (facade, queue, asked) in new[] { (live, prompts.Reader, block), (replay, replayPrompts.Reader, replayBlock) })
        {
            await Submit(facade, asked, new DeclareBlockersCommand([new(kami.InstanceId, drake.InstanceId)]));
            var blocker = Named(facade.Bob, "Traproot Kami");
            await Until(facade, queue, _ => blocker.MarkedDamage == 2);
            Assert.Equal(20, facade.Bob.LifeTotal);
            Assert.Equal(3, blocker.GetEffectiveToughness());
        }
        Assert.Equal(Fingerprint(live), Fingerprint(replay));
    }

    private static GameFacade Position() => LiveTable.Create(
        new Seat(Battlefield: ["Wind Drake"]),
        new Seat(Battlefield: ["Forest", "Traproot Kami"]),
        new Seat(Battlefield: ["Forest"]),
        new Seat(Battlefield: ["Forest"])).Facade;

    private static Permanent Named(Player player, string name) =>
        player.Zones.Battlefield.CardsView.OfType<Permanent>().Single(card => card.Name == name);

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
