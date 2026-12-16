using System.Text.Json;
using System.Threading.Channels;
using Majik.Bot;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Toxic in a saved game, for the bot, and when the attacked player leaves (CR 702.164, 800.4).</summary>
public sealed partial class ToxicLinesInAGameTests
{
    private const int ReplaySeed = 4891;
    private const string Attacker = "Branchblight Stalker";

    [Fact]
    public async Task ASavedAttackReplaysTheSamePoisonAndABlockedBranchStaysIndependent()
    {
        using var game = ReplayPosition();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = game.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(ReplaySeed));
        var attack = await Until(game, prompts.Reader, p => p.AttackOptions is not null);
        var source = Find(game.Alice, Attacker);
        await Submit(game, attack, new DeclareAttackersCommand([new(source.InstanceId, game.Bob.Id)]));
        var block = await Until(game, prompts.Reader, p => p.BlockOptions is not null);
        var wall = Find(game.Bob, "Hover Barrier");

        // The bot blocks legally, and the same seed blocks the same way.
        var request = new BlockRequest(game.Bob, [source], [wall], game.Game.Services.Effects);
        var context = new GameContext(game.Bob, game.Seats, game.Alice, game.Game.TurnNumber, StepStateType.DeclareBlockers,
            game.LiveStack).Declaring(request);
        var first = await BotSeat.Create(game.Bob, "Toxic proof", seed: ReplaySeed).DeclareBlockersAsync(context, request.Attackers, request.Eligible);
        var again = await BotSeat.Create(game.Bob, "Toxic proof", seed: ReplaySeed).DeclareBlockersAsync(context, request.Attackers, request.Eligible);
        Assert.Null(request.Check(first));
        Assert.Equal(first.Blockers, again.Blockers);

        var initial = Fingerprint(game);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;
        await Finish(game, prompts.Reader, block, blocked: false);
        var unblocked = Fingerprint(game);
        foreach (var blocked in new[] { false, true })
        {
            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(snapshot, ReplayPosition,
                onFacadeCreated: f => f.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
            PromptDto offer;
            do { offer = await replayPrompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound); }
            while (offer.BlockOptions is null);
            Assert.Equal(initial, Fingerprint(replay));
            await Finish(replay, replayPrompts.Reader, offer, blocked);
            if (!blocked) Assert.Equal(unblocked, Fingerprint(replay));
            Assert.Equal(unblocked, Fingerprint(game));
        }
    }

    /// <summary>CR 506.4c, 800.4a: the attack on a player who conceded never moves to another player.</summary>
    [Fact]
    public async Task IfTheAttackedPlayerConcedesNobodyElseIsPoisoned()
    {
        var table = LiveTable.Create(new Seat(Battlefield: [Attacker]), new Seat(Battlefield: ["Hover Barrier"]), new Seat());
        using var game = table.Facade;
        var source = Find(table.Alice, Attacker);
        table.Attack.Add(source.InstanceId);
        Task? departure = null;
        var hits = new List<CombatDamageDealtEvent>();
        var attacks = new List<CreatureAttacksEvent>();
        game.EventBus.Subscribe<CombatDamageDealtEvent>(hits.Add);
        game.EventBus.Subscribe<CreatureAttacksEvent>(attacks.Add);
        table.CancelPrompt = p =>
        {
            if (p.BlockOptions is null) return false;
            departure = game.ConcedeAsync(table.Bob.Id);
            return true;
        };
        await table.RunAsync(_ => null);

        Assert.Empty(table.Problems);
        Assert.NotNull(departure);
        await departure.WaitAsync(HangGuard.Bound);
        Assert.Same(table.Bob, Assert.Single(attacks).DefendingPlayerOrPlaneswalker);
        Assert.Empty(hits);
        Assert.Equal(0, table.Carol.PoisonCounters);
        Assert.Equal(20, table.Carol.LifeTotal);
    }

    private static async Task Finish(GameFacade game, ChannelReader<PromptDto> prompts, PromptDto block, bool blocked)
    {
        var source = Find(game.Alice, Attacker);
        var wall = Find(game.Bob, "Hover Barrier");
        await Submit(game, block, new DeclareBlockersCommand(blocked ? [new(wall.InstanceId, source.InstanceId)] : []));
        await Until(game, prompts, _ => game.CurrentPhase == StepStateType.CombatDamage);
        Assert.Equal(blocked ? 20 : 17, game.Bob.LifeTotal);
        Assert.Equal(blocked ? 0 : 2, game.Bob.PoisonCounters);
    }

    private static GameFacade ReplayPosition()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(ReplaySeed));
        return LiveTable.Create(new Seat(Battlefield: [Attacker]), new Seat(Battlefield: ["Hover Barrier"]),
            new Seat()).Facade;
    }

    private static Permanent Find(Majik.Core.Players.Player player, string name) =>
        (Permanent)player.Zones.Battlefield.GetCards().Single(c => c.Name == name);

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);

    private static async Task<PromptDto> Until(GameFacade game, ChannelReader<PromptDto> prompts, Func<PromptDto, bool> stop)
    {
        while (true)
        {
            var prompt = await prompts.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            if (stop(prompt)) return prompt;
            await Submit(game, prompt, SnapshotReplayTests.NextCommand(game, prompt));
        }
    }

    private static Task Submit(GameFacade game, PromptDto prompt, GameCommand command) =>
        game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
}
