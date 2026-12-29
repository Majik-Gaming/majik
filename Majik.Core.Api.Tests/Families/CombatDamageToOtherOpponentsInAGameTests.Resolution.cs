using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class CombatDamageToOtherOpponentsInAGameTests
{
    [Fact]
    public Task ARecipientWhoConcedesDuringReplacementDoesNotCancelDamageToAnotherOpponent() =>
        CheckDamageWhenARecipientConcedes(Hydra, 8, dealsToDefender: false);

    internal static async Task CheckDamageWhenARecipientConcedes(
        string name, int amount, bool dealsToDefender)
    {
        using var game = Table(4);
        var source = (Permanent)game.Place(game.Alice, name);
        var leaving = game.Carol;
        var waiting = new PendingReplacement();
        game.SetAgent(leaving, waiting);
        game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
            (intent, _) => !intent.IsCombatDamage && intent.TargetPlayer == leaving,
            (intent, _) => intent with { Amount = intent.Amount * 2 }, tag: "Double the damage"));
        game.Services.Replacements.Register(new LambdaReplacement<DamageIntent>(
            (intent, _) => !intent.IsCombatDamage && intent.TargetPlayer == leaving,
            (intent, _) => intent with { Amount = intent.Amount - 1 }, tag: "Reduce the damage"));
        var damage = game.Record<DamageDealtEvent>();
        var turn = Attack(game, source, game.Bob);
        try
        {
            Assert.Same(waiting.Asked.Task, await Task.WhenAny(turn, waiting.Asked.Task).WaitAsync(HangGuard.Bound));
            Assert.DoesNotContain(damage, hit => hit.DamageType == DamageType.Ability);
            await game.Game.ConcedeWhenNextChecked(leaving).WaitAsync(HangGuard.Bound);
        }
        finally
        {
            waiting.Answer.TrySetResult(0);
            await turn.WaitAsync(HangGuard.Bound);
        }
        Assert.True(leaving.HasLost);
        var dealt = damage.Where(hit => hit.DamageType == DamageType.Ability).ToArray();
        Player[] recipients = dealsToDefender ? [game.Bob, game.Players[3]] : [game.Players[3]];
        Assert.Equal(recipients, dealt.Select(hit => hit.TargetPlayer));
        Assert.All(dealt, hit => Assert.Equal(amount, hit.Amount));
        Assert.Equal(20 - amount, game.Players[3].LifeTotal);
    }

    private sealed class PendingReplacement : StubAgent, IPlayerAgent
    {
        internal TaskCompletionSource Asked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource<int> Answer { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<PriorityAction> ChoosePriorityActionAsync(GameContext ctx, CancellationToken ct) =>
            Task.FromResult(PriorityAction.Pass);

        public Task<int> ChooseReplacementOrderAsync(GameContext ctx, IReadOnlyList<string> options, CancellationToken ct)
        {
            Assert.Equal(2, options.Count);
            Asked.TrySetResult();
            return Answer.Task.WaitAsync(ct);
        }
    }

    [Fact]
    public async Task ReloadingAnAnnouncedHitRestoresTheReceiptAndTheFinalBoard()
    {
        const int seed = 350978310;
        static GameFacade Position() => LiveTable.Create(new Seat(Battlefield: [Hydra]), new Seat(), new Seat(), new Seat()).Facade;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var source = Assert.Single(live.Alice.Zones.Battlefield.GetCards());
        var offer = await Next(prompts);
        while (live.LiveStack.Top is not TriggeredAbility)
        {
            var command = offer.AttackOptions?.Any(option => option.AttackerId == source.InstanceId) == true
                ? new DeclareAttackersCommand([new(source.InstanceId, live.Seats[1].Id)])
                : SnapshotReplayTests.NextCommand(live, offer);
            offer = await Answer(live, prompts, offer, command);
        }

        var firing = Assert.IsType<TriggeredAbility>(live.LiveStack.Top);
        Assert.Equal(8, firing.TriggeringAmount);
        Assert.Same(live.Seats[1], firing.TriggeringPlayer);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            facade => facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var newer)) restored = newer;
        var restoredFiring = Assert.IsType<TriggeredAbility>(replay.LiveStack.Top);
        Assert.Equal((firing.Id, firing.SourceObject, firing.TriggeringAmount, firing.TriggeringPlayer?.Id),
            (restoredFiring.Id, restoredFiring.SourceObject, restoredFiring.TriggeringAmount, restoredFiring.TriggeringPlayer?.Id));

        Assert.Equal(await Finish(live, prompts, offer), await Finish(replay, replayPrompts, restored));

        static Task<PromptDto> Next(Channel<PromptDto> queue) => queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static async Task<PromptDto> Answer(GameFacade facade, Channel<PromptDto> queue, PromptDto prompt, GameCommand command)
        {
            await facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            return await Next(queue);
        }

        static async Task<(string Fingerprint, string DamageEvents)> Finish(GameFacade facade, Channel<PromptDto> queue, PromptDto prompt)
        {
            var damage = new List<string>();
            using var events = facade.Subscribe(delivered =>
            {
                if (delivered.Type == nameof(DamageDealtEvent)) damage.Add(delivered.Payload.GetRawText());
            });
            var lifeBefore = facade.Seats.Select(seat => seat.LifeTotal).ToArray();
            while (facade.LiveStack.Count > 0)
                prompt = await Answer(facade, queue, prompt, new PassPriorityCommand());
            Assert.Equal(new[] { 0, 0, -8, -8 }, facade.Seats.Select((seat, index) => seat.LifeTotal - lifeBefore[index]));
            Assert.Equal(2, damage.Count);
            return (StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount), string.Join("\n", damage));
        }
    }
}
