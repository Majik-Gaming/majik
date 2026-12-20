using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class LeylineTyrantInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SavingAtTheAmountOrLaterTargetPromptReplaysOnePaymentAndOneHit(bool atTarget)
    {
        const int seed = 4321;
        static GameFacade Position() => LiveTable.Create(
            new Seat(Hand: ["Terminate"], Battlefield: [Tyrant, "Swamp", "Mountain", "Mountain", "Mountain"]),
            new Seat(), new Seat(), new Seat()).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var livePrompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(prompt => livePrompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(seed));
        var liveCard = live.Alice.Zones.Battlefield.GetCards().Single(card => card.Name == Tyrant);
        var prompt = await AdvanceToSavedPrompt(live, liveCard, livePrompts);
        if (!atTarget)
        {
            var before = Fingerprint(live);
            var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                live.SubmitAsync(new ChooseXCommand(4) { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound));
            refusal.Message.Should().Contain("that amount is not payable");
            Fingerprint(live).Should().Be(before);
        }
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            onFacadeCreated: facade => facade.SubscribePrompts(question => replayPrompts.Writer.TryWrite(question)))
            .WaitAsync(HangGuard.Bound);
        var replayCard = replay.Alice.Zones.Graveyard.GetCards().Single(card => card.Name == Tyrant);
        PromptDto restored;
        do { restored = await Next(replayPrompts); }
        while (!IsSavedPrompt(replay, restored));
        restored.PlayerId.Should().Be(prompt.PlayerId);
        restored.ExpectedKinds.Should().Equal(prompt.ExpectedKinds);
        (restored.Candidates ?? []).Select(candidate => candidate.InstanceId)
            .Should().BeEquivalentTo((prompt.Candidates ?? []).Select(candidate => candidate.InstanceId));
        (restored.PlayerCandidates ?? []).Select(candidate => candidate.Id)
            .Should().BeEquivalentTo((prompt.PlayerCandidates ?? []).Select(candidate => candidate.Id));
        Fingerprint(replay).Should().Be(Fingerprint(live));

        foreach (var (game, card, waiting, questions) in new[]
        {
            (live, liveCard, prompt, livePrompts),
            (replay, replayCard, restored, replayPrompts),
        })
        {
            var damage = new List<DamageDealtEvent>();
            game.EventBus.Subscribe<DamageDealtEvent>(damage.Add);
            var next = waiting;
            for (var step = 0; step < 24; step++)
            {
                await Answer(game, card, next);
                if (damage.Count > 0) break;
                next = await Next(questions);
            }
            var hit = damage.Should().ContainSingle().Which;
            (hit.SourceInstanceId, hit.TargetPlayer?.Id, hit.Amount, hit.DamageType)
                .Should().Be((card.InstanceId, game.Game.PlayersAsSetUp[3].Id, 2, DamageType.Ability));
            game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Count(land => land.IsTapped).Should().Be(4);
        }
        Fingerprint(replay).Should().Be(Fingerprint(live));

        bool IsSavedPrompt(GameFacade game, PromptDto question) => atTarget
            ? question.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))
                && question.PlayerCandidates?.Any(candidate => candidate.Id == game.Game.PlayersAsSetUp[3].Id) == true
            : question.ExpectedKinds.Contains(nameof(ChooseXCommand));

        async Task<PromptDto> AdvanceToSavedPrompt(GameFacade game, ICard card, Channel<PromptDto> queue)
        {
            for (var step = 0; step < 48; step++)
            {
                var next = await Next(queue);
                if (IsSavedPrompt(game, next)) return next;
                await Answer(game, card, next);
            }
            throw new InvalidOperationException("The game did not reach the requested Leyline Tyrant prompt.");
        }

        static Task<PromptDto> Next(Channel<PromptDto> queue) =>
            queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static string Fingerprint(GameFacade game) => StateFingerprint.Of(game.Game.Players,
            game.LiveStack, game.Game.Services.Triggers.PendingCount, includeStackIdentity: true);

        static Task Answer(GameFacade game, ICard card, PromptDto question)
        {
            var spell = game.Alice.Zones.Hand.GetCards().FirstOrDefault(c => c.Name == "Terminate");
            GameCommand command;
            if (spell is not null && question.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true)
                command = LiveTable.Cast(spell);
            else if (question.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)))
                command = new ChooseTargetsCommand([card.Zone == ZoneType.Battlefield ? card.InstanceId : game.Game.PlayersAsSetUp[3].Id]);
            else if (question.ExpectedKinds.Contains(nameof(ChooseYesNoCommand)))
                command = new ChooseYesNoCommand(true);
            else if (question.ExpectedKinds.Contains(nameof(ChooseXCommand)))
                command = new ChooseXCommand(2);
            else if (question.ExpectedKinds.Contains(nameof(ChooseManaCommand)))
                command = new ChooseManaCommand([]);
            else command = SnapshotReplayTests.NextCommand(game, question);
            return game.SubmitAsync(command with { PlayerId = question.PlayerId }).WaitAsync(HangGuard.Bound);
        }
    }
}
