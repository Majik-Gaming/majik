using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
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

    // CR 506.4a, 508.1c. Removing the bonus that enabled an attack leaves the declaration in place.
    [Fact]
    public async Task AnAttackThatLosesItsPermissionSurvivesReplayAndTakeBack()
    {
        const string sentry = "Bristlepack Sentry";
        const string anthem = "Glorious Anthem";
        const string disenchant = "Disenchant";
        using var game = SentryPosition();
        var queue = Channel.CreateUnbounded<PromptDto>();
        using var subscription = game.SubscribePrompts(p => queue.Writer.TryWrite(p));
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var attacks = await Advance(game, queue.Reader, p => p.AttackOptions is not null);
        var attacker = Id(game.Alice, sentry);
        Assert.Contains(attacks.AttackOptions!, option => option.AttackerId == attacker && option.DefenderIds.Contains(game.Bob.Id));
        await game.SubmitAsync(new DeclareAttackersCommand([new(attacker, game.Bob.Id)]) { PlayerId = game.Alice.Id })
            .WaitAsync(HangGuard.Bound);
        var cast = await Advance(game, queue.Reader, p => game.CurrentPhase == StepStateType.DeclareAttackers
            && p.PlayerId == game.Bob.Id && p.ExpectedKinds.Contains(nameof(CastSpellCommand)));
        var beforeRemoval = Save(game);
        var beforeFingerprint = Fingerprint(game);
        var spell = game.Bob.Zones.Hand.GetCards().Single(c => c.Name == disenchant);
        await game.SubmitAsync(new CastSpellCommand(spell.InstanceId, [], null, null)
            { PlayerId = cast.PlayerId }).WaitAsync(HangGuard.Bound);
        var target = await Advance(game, queue.Reader, p => p.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)));
        await game.SubmitAsync(new ChooseTargetsCommand([Id(game.Alice, anthem)]) { PlayerId = target.PlayerId })
            .WaitAsync(HangGuard.Bound);
        var payment = await Advance(game, queue.Reader, p => p.ExpectedKinds.Contains(nameof(ChooseManaCommand)));
        var plains = game.Bob.Zones.Battlefield.GetCards().Where(card => card.Name == "Plains")
            .Select(card => card.InstanceId).ToArray();
        await game.SubmitAsync(new ChooseManaCommand(plains) { PlayerId = payment.PlayerId })
            .WaitAsync(HangGuard.Bound);
        await Advance(game, queue.Reader, p => p.BlockOptions is not null);
        CheckAttack(game, 3);
        var saved = Save(game);
        var afterFingerprint = Fingerprint(game);
        var noBlocks = new DeclareBlockersCommand([]) { PlayerId = game.Bob.Id };
        await game.SubmitAsync(noBlocks).WaitAsync(HangGuard.Bound);
        await Advance(game, queue.Reader, _ => game.CurrentPhase == StepStateType.PostCombatMain);
        Assert.Equal(17, game.Bob.LifeTotal);

        var replayQueue = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, SentryPosition,
            rebuilt => rebuilt.SubscribePrompts(p => replayQueue.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        CheckAttack(replay, 3);
        Assert.Equal(afterFingerprint, Fingerprint(replay));
        PromptDto replayed;
        do replayed = await replayQueue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (replayed.BlockOptions is null);
        await replay.SubmitAsync(noBlocks).WaitAsync(HangGuard.Bound);
        await Advance(replay, replayQueue.Reader, _ => replay.CurrentPhase == StepStateType.PostCombatMain);
        Assert.Equal(Fingerprint(game), Fingerprint(replay));

        // Take back the removal by replaying the accepted prefix that ends at the same priority window.
        using var takenBack = await GameFacade.FromSnapshot(saved with { Log = beforeRemoval.Log }, SentryPosition)
            .WaitAsync(HangGuard.Bound);
        CheckAttack(takenBack, 4);
        Assert.Equal(beforeFingerprint, Fingerprint(takenBack));

        static GameFacade SentryPosition()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
            return LiveTable.Create(new Seat(Battlefield: [sentry, anthem]),
                new Seat(Hand: [disenchant], Battlefield: ["Plains", "Plains", "Grizzly Bears"])).Facade;
        }

        static void CheckAttack(GameFacade current, int power)
        {
            var creature = Assert.IsAssignableFrom<Permanent>(
                current.Alice.Zones.Battlefield.GetCards().Single(card => card.Name == sentry));
            Assert.True(current.Game.Combat!.IsAttacking(creature));
            Assert.True(creature.HasEffectiveKeyword("Defender"));
            Assert.Equal(power, creature.GetEffectivePower());
        }
    }

    // CR 601.2i. A turn's historic cast is remembered by a game saved between the cast and the attack.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AHistoricCastBeforeTheSaveStillStopsTheBlockAfterIt(bool cast)
    {
        const string runner = "Relic Runner";
        const string relic = "Ornithopter";
        using var game = RunnerPosition();
        var queue = Channel.CreateUnbounded<PromptDto>();
        using var subscription = game.SubscribePrompts(p => queue.Writer.TryWrite(p));
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        await Advance(game, queue.Reader, p => game.CurrentPhase == StepStateType.PreCombatMain && p.PlayerId == game.Alice.Id
            && p.ExpectedKinds.Contains(nameof(CastSpellCommand)));
        if (cast)
        {
            var spell = game.Alice.Zones.Hand.GetCards().Single(card => card.Name == relic);
            await game.SubmitAsync(new CastSpellCommand(spell.InstanceId, [], null, null) { PlayerId = game.Alice.Id })
                .WaitAsync(HangGuard.Bound);
        }
        else await game.SubmitAsync(new PassPriorityCommand { PlayerId = game.Alice.Id }).WaitAsync(HangGuard.Bound);
        await Advance(game, queue.Reader, p => p.AttackOptions is not null);
        Assert.Equal(cast, game.Alice.Zones.Battlefield.GetCards().Any(card => card.Name == relic));
        var saved = Save(game);

        var replayQueue = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, RunnerPosition,
            rebuilt => rebuilt.SubscribePrompts(p => replayQueue.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        PromptDto replayed;
        do replayed = await replayQueue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
        while (replayed.AttackOptions is null);
        await CheckBlocks(game, queue.Reader);
        await CheckBlocks(replay, replayQueue.Reader);
        Assert.Equal(Fingerprint(game), Fingerprint(replay));

        async Task CheckBlocks(GameFacade current, ChannelReader<PromptDto> prompts)
        {
            Guid quick = Id(current.Alice, runner), giant = Id(current.Alice, Attacker), bear = Id(current.Bob, Ground);
            await current.SubmitAsync(new DeclareAttackersCommand([new(quick, current.Bob.Id), new(giant, current.Bob.Id)])
                { PlayerId = current.Alice.Id }).WaitAsync(HangGuard.Bound);
            var blocks = await Advance(current, prompts, p => p.BlockOptions is not null);
            Assert.Equal((cast ? new[] { (bear, giant) } : [(bear, quick), (bear, giant)]).ToHashSet(), Offered(blocks).ToHashSet());
        }

        static GameFacade RunnerPosition()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
            return LiveTable.Create(new Seat(Hand: [relic], Battlefield: [runner, Attacker]), new Seat(Battlefield: [Ground])).Facade;
        }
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
