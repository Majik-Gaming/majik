using System.Text.Json;
using System.Threading.Channels;
using Majik.Bot;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class WitherLinesInAGameTests
{
    private const int ReplaySeed = 6449;

    [Fact]
    public async Task ABlockedAttackReplaysTheSamePlacementAndAnUnblockedBranchStaysIndependent()
    {
        using var game = ReplayPosition();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = game.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(ReplaySeed));
        var attack = await Until(game, prompts.Reader, p => p.AttackOptions is not null);
        var source = Find(game.Alice, "Harvest Gwyllion");
        await Submit(game, attack, new DeclareAttackersCommand([new(source.InstanceId, game.Bob.Id)]));
        var block = await Until(game, prompts.Reader, p => p.BlockOptions is not null);
        var wall = Find(game.Bob, "Hover Barrier");
        Assert.Equal(source.InstanceId, Assert.Single(Assert.Single(block.BlockOptions!).AttackerIds));
        Assert.Equal(wall.InstanceId, block.BlockOptions![0].BlockerId);

        var request = new BlockRequest(game.Bob, [source], [wall], game.Game.Services.Effects);
        var context = new GameContext(game.Bob, game.Seats, game.Alice, game.Game.TurnNumber, StepStateType.DeclareBlockers,
            game.LiveStack).Declaring(request);
        var bot = BotSeat.Create(game.Bob, "Wither proof", seed: ReplaySeed);
        Assert.Null(request.Check(await bot.DeclareBlockersAsync(context, request.Attackers, request.Eligible)));

        var initial = Fingerprint(game);
        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;
        await Finish(game, prompts.Reader, block, blocked: true);
        var blockedState = Fingerprint(game);
        foreach (var blocked in new[] { true, false })
        {
            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replay = await GameFacade.FromSnapshot(snapshot, ReplayPosition,
                onFacadeCreated: f => f.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
            PromptDto offer;
            do { offer = await replayPrompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound); }
            while (offer.BlockOptions is null);
            Assert.Equal(initial, Fingerprint(replay));
            await Finish(replay, replayPrompts.Reader, offer, blocked);
            if (blocked) Assert.Equal(blockedState, Fingerprint(replay));
            Assert.Equal(blockedState, Fingerprint(game));
        }
    }

    [Fact]
    public async Task IfTheAttackingControllerConcedesTheWitherAttackerDealsNoDamage()
    {
        var table = LiveTable.Create(new Seat(), new Seat(Battlefield: ["Hover Barrier"]),
            new Seat(Battlefield: ["Harvest Gwyllion"]));
        using var game = table.Facade;
        var source = Find(table.Carol, "Harvest Gwyllion");
        var wall = Find(table.Bob, "Hover Barrier");
        // The attacker is owned by a survivor, so conceding ends control and removes it from combat (CR 800.4a).
        game.Game.Services.Effects.Register(ControlEffects.Gain(source, table.Alice));
        source.ClearSummoningSickness();
        Assert.Same(table.Carol, source.Owner);
        table.Attack.Add(source.InstanceId);
        Task? departure = null;
        var hits = new List<CombatDamageDealtEvent>();
        game.EventBus.Subscribe<CombatDamageDealtEvent>(hits.Add);
        table.CancelPrompt = p =>
        {
            if (p.BlockOptions is null) return false;
            departure = game.ConcedeAsync(table.Alice.Id);
            return true;
        };
        await table.RunAsync(_ => null);

        Assert.Empty(table.Problems);
        Assert.NotNull(departure);
        await departure.WaitAsync(HangGuard.Bound);
        Assert.Empty(hits);
        Assert.Same(table.Carol, source.Controller);
        Assert.Equal(ZoneType.Battlefield, source.Zone);
        Assert.Equal(20, table.Bob.LifeTotal);
        Assert.Equal(0, wall.Counters.Count(CounterType.MinusOneMinusOne));
    }

    private static async Task Finish(GameFacade game, ChannelReader<PromptDto> prompts, PromptDto block, bool blocked)
    {
        var source = Find(game.Alice, "Harvest Gwyllion");
        var wall = Find(game.Bob, "Hover Barrier");
        await Submit(game, block, new DeclareBlockersCommand(blocked ? [new(wall.InstanceId, source.InstanceId)] : []));
        await Until(game, prompts, _ => game.CurrentPhase == StepStateType.CombatDamage);
        Assert.Equal(blocked ? 20 : 18, game.Bob.LifeTotal);
        Assert.Equal(blocked ? 2 : 0, wall.Counters.Count(CounterType.MinusOneMinusOne));
        Assert.Equal(0, game.Bob.PoisonCounters);
    }

    private static GameFacade ReplayPosition()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(ReplaySeed));
        return LiveTable.Create(new Seat(Battlefield: ["Harvest Gwyllion"]), new Seat(Battlefield: ["Hover Barrier"]),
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
