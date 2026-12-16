
using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class CombatDamageByToughnessReplayTests
{
    private const int Seed = 6374;

    [Fact]
    public async Task AThreeSeatTrampleDivisionKeepsItsBudgetAfterSaveAndReplay()
    {
        using var original = Position();
        var originalPrompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = original.SubscribePrompts(p => originalPrompts.Writer.TryWrite(p));
        await original.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(Seed));
        var offer = await ToDivision(original, originalPrompts.Reader);

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(original.SaveSnapshot()))!;
        var copyPrompts = Channel.CreateUnbounded<PromptDto>();
        using var copy = await GameFacade.FromSnapshot(snapshot, Position,
            onFacadeCreated: f => f.SubscribePrompts(p => copyPrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        PromptDto restored;
        do { restored = await copyPrompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound); }
        while (restored.DamageDivisionView is not { Combat: true });

        Assert.Equal(5, offer.DamageDivisionView!.TotalDamage);
        Assert.Equal(5, restored.DamageDivisionView!.TotalDamage);
        Assert.Equal(offer.DamageDivisionView.Targets.ToArray(), restored.DamageDivisionView.Targets.ToArray());
        Assert.Equal(Fingerprint(original), Fingerprint(copy));

        var outcomes = new List<(string Fingerprint, int Life)>();
        foreach (var (game, prompt, feed) in new[] { (original, offer, originalPrompts.Reader), (copy, restored, copyPrompts.Reader) })
        {
            var hits = new List<int>();
            var dealt = new TaskCompletionSource<(string, int)>(TaskCreationOptions.RunContinuationsAsynchronously);
            game.EventBus.Subscribe<CombatDamageDealtEvent>(e =>
            {
                if (e.Source.Name != "Memnite") return;
                hits.Add(e.Amount);
                if (hits.Count == 2) dealt.TrySetResult((Fingerprint(game), game.Bob.LifeTotal));
            });
            var targets = prompt.DamageDivisionView!.Targets;
            var bad = new ChooseDamageDivisionCommand([new(targets[0].TargetId, 2), new(targets[1].TargetId, 4)]);
            await Submit(game, prompt, bad);
            var retry = await feed.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            Assert.Equal(5, retry.DamageDivisionView!.TotalDamage);
            Assert.Empty(hits);
            await Submit(game, retry, new ChooseDamageDivisionCommand([new(targets[0].TargetId, 2), new(targets[1].TargetId, 3)]));

            var outcome = await dealt.Task.WaitAsync(HangGuard.Bound);
            Assert.Equal(new[] { 2, 3 }, hits);
            outcomes.Add(outcome);
        }
        Assert.Equal(17, outcomes[0].Life);
        Assert.Equal(outcomes[0], outcomes[1]);
    }

    private static async Task<PromptDto> ToDivision(GameFacade game, ChannelReader<PromptDto> prompts)
    {
        var attacker = game.Alice.Zones.Battlefield.GetCards().Single(c => c.Name == "Memnite");
        var blocker = game.Bob.Zones.Battlefield.GetCards().Single(c => c.Name == "Grizzly Bears");
        while (true)
        {
            var prompt = await prompts.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
            if (prompt.DamageDivisionView is { Combat: true }) return prompt;
            GameCommand command = prompt switch
            {
                { AttackOptions: not null } =>
                    new DeclareAttackersCommand([new(attacker.InstanceId, game.Bob.Id)]),
                { AttackerBlockRules: not null } when prompt.PlayerId == game.Bob.Id =>
                    new DeclareBlockersCommand([new(blocker.InstanceId, attacker.InstanceId)]),
                _ => SnapshotReplayTests.NextCommand(game, prompt),
            };
            await Submit(game, prompt, command);
        }
    }

    private static GameFacade Position()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var table = LiveTable.Create(new Seat(Battlefield: ["Doran, the Siege Tower", "Memnite"]),
            new Seat(Battlefield: ["Grizzly Bears"]), new Seat());
        var memnite = (Permanent)table.In(table.Alice, ZoneType.Battlefield, "Memnite");
        var effects = table.Facade.Game.Services.Effects;
        effects.Register(PtEffects.BecomesPt(memnite, 0, 5));
        effects.Register(AbilityEffects.Grant(memnite, "Trample"));
        return table.Facade;
    }

    private static Task Submit(GameFacade game, PromptDto prompt, GameCommand command) =>
        game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);

    private static string Fingerprint(GameFacade game) =>
        StateFingerprint.Of(game.Seats, game.LiveStack, game.Triggers.PendingCount, includeStackIdentity: true);
}
