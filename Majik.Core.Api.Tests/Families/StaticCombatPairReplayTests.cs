using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>CR 509.1b. The live declaration and the declaration rebuilt from a saved game judge the same
/// pairs. A hostile answer leaves the declaration and the command log alone.</summary>
public sealed class StaticCombatPairReplayTests
{
    private const int Seed = 126;
    private const string Attacker = "Hill Giant";
    private const string Flying = "Serra Angel";
    private const string Ground = "Grizzly Bears";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task BlockOffersRefusalsAndDamageSurviveSaveAndReplay(int seats)
    {
        using var game = Position(seats);
        var queue = Channel.CreateUnbounded<PromptDto>();
        using var subscription = game.SubscribePrompts(p => queue.Writer.TryWrite(p));
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var blocks = await Advance(game, queue.Reader, p => p.BlockOptions is not null);
        var attacker = Id(game.Alice, Attacker);
        var flying = Id(game.Bob, Flying);
        var ground = Id(game.Bob, Ground);
        Assert.Equal([(ground, attacker)], Offered(blocks));
        var saved = Save(game);
        var fingerprint = Fingerprint(game);

        var hostile = new DeclareBlockersCommand([new(flying, attacker)]) { PlayerId = game.Bob.Id };
        await Assert.ThrowsAsync<InvalidOperationException>(() => game.SubmitAsync(hostile).WaitAsync(HangGuard.Bound));
        Assert.Equal(saved.Log.Count, game.SaveSnapshot().Log.Count);
        Assert.Equal(fingerprint, Fingerprint(game));

        var replayQueue = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, () => Position(seats),
            rebuilt => rebuilt.SubscribePrompts(p => replayQueue.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        PromptDto replayed;
        do replayed = await replayQueue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (replayed.BlockOptions is null);
        Assert.Equal(Offered(blocks), Offered(replayed));
        Assert.Equal(fingerprint, Fingerprint(replay));

        var legal = new DeclareBlockersCommand([new(ground, attacker)]) { PlayerId = game.Bob.Id };
        await game.SubmitAsync(legal).WaitAsync(HangGuard.Bound);
        await replay.SubmitAsync(legal).WaitAsync(HangGuard.Bound);
        await Advance(game, queue.Reader, _ => game.CurrentPhase == StepStateType.PostCombatMain);
        await Advance(replay, replayQueue.Reader, _ => replay.CurrentPhase == StepStateType.PostCombatMain);
        Assert.Equal(20, game.Bob.LifeTotal);
        Assert.Contains(game.Bob.Zones.Graveyard.GetCards(), card => card.Name == Ground);
        Assert.Equal(Fingerprint(game), Fingerprint(replay));
    }

    private static GameFacade Position(int seats)
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var alice = new Seat(Battlefield: ["Bower Passage", Attacker]);
        var bob = new Seat(Battlefield: [Flying, Ground]);
        return (seats == 2 ? LiveTable.Create(alice, bob) : LiveTable.Create(alice, bob, new(), new())).Facade;
    }

    private static async Task<PromptDto> Advance(GameFacade game, ChannelReader<PromptDto> queue, Func<PromptDto, bool> stop)
    {
        for (var i = 0; i < 60; i++)
        {
            var prompt = await queue.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            if (stop(prompt)) return prompt;
            var next = prompt.AttackOptions is null ? SnapshotReplayTests.NextCommand(game, prompt)
                : new DeclareAttackersCommand([new(Id(game.Alice, Attacker), game.Bob.Id)]);
            await game.SubmitAsync(next with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        }
        throw new InvalidOperationException("The expected combat prompt was not reached.");
    }

    private static Guid Id(Majik.Core.Players.Player player, string name) =>
        player.Zones.Battlefield.GetCards().Single(card => card.Name == name).InstanceId;

    private static (Guid, Guid)[] Offered(PromptDto prompt) =>
        [.. prompt.BlockOptions!.SelectMany(option => option.AttackerIds.Select(id => (option.BlockerId, id)))];

    private static GameSnapshot Save(GameFacade game) =>
        JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount);
}
