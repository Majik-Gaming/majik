using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class JoinedSourcePowerReplayTests
{
    private const string Dragon = "Caldera Pyremaw";
    private const int Seed = 350978310;

    [Fact]
    public async Task SaveAtTheTargetChoiceReplaysTheSameCounterAndDamage()
    {
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        using var live = Position();
        var livePrompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => livePrompts.Writer.TryWrite(prompt));
        var instant = live.Alice.Zones.Hand.GetCards().Single(card => card.Name == "Consider");
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 2, rng: new GameRandom(Seed));

        PromptDto offer;
        while (true)
        {
            offer = await Next(livePrompts);
            if (offer.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))) break;
            var action = offer.LegalActions?.CastableCardIds.Contains(instant.InstanceId) == true
                ? LiveTable.Cast(instant) : Continue(live, offer);
            await live.SubmitAsync(action with { PlayerId = offer.PlayerId }).WaitAsync(HangGuard.Bound);
        }
        Assert.Equal(live.Alice.Id, offer.PlayerId);
        Assert.Equal(3, offer.PlayerCandidates!.Count);
        var leaver = live.Seats[2].Id;
        await live.ConcedeAsync(leaver).WaitAsync(HangGuard.Bound);
        do { offer = await Next(livePrompts); }
        while (!offer.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)) || offer.PlayerCandidates?.Count != 2);
        Assert.DoesNotContain(offer.PlayerCandidates, player => player.Id == leaver);

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(Seed));
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            onFacadeCreated: facade => facade.SubscribePrompts(prompt => replayPrompts.Writer.TryWrite(prompt)))
            .WaitAsync(HangGuard.Bound);
        PromptDto restored;
        do { restored = await Next(replayPrompts); }
        while (!restored.ExpectedKinds.Contains(nameof(ChooseTargetsCommand)) || restored.PlayerCandidates?.Count != 2);

        Assert.Equal(offer.PlayerId, restored.PlayerId);
        Assert.Equal(offer.PlayerCandidates.Select(candidate => candidate.Id),
            restored.PlayerCandidates.Select(candidate => candidate.Id));
        Assert.Equal(Fingerprint(live), Fingerprint(replay));

        foreach (var (facade, prompts) in new[] { (live, livePrompts), (replay, replayPrompts) })
        {
            var damage = new List<DamageDealtEvent>();
            facade.EventBus.Subscribe<DamageDealtEvent>(damage.Add);
            await facade.SubmitAsync(new ChooseTargetsCommand([facade.Bob.Id]) { PlayerId = facade.Alice.Id })
                .WaitAsync(HangGuard.Bound);
            for (var i = 0; damage.Count == 0 && i < 20; i++)
            {
                var prompt = await Next(prompts);
                await facade.SubmitAsync(Continue(facade, prompt) with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            }

            var source = Assert.IsAssignableFrom<Permanent>(facade.Alice.Zones.Battlefield.GetCards().Single(card => card.Name == Dragon));
            Assert.Equal(2, source.Counters.Count(CounterType.PlusOnePlusOne));
            var hit = Assert.Single(damage);
            Assert.Equal((source.InstanceId, facade.Bob.Id, 5), (hit.SourceInstanceId, hit.TargetInstanceId, hit.Amount));
        }
        Assert.Equal(Fingerprint(live), Fingerprint(replay));
    }

    private static GameFacade Position() =>
        LiveTable.Create(new Seat(Hand: ["Consider"], Battlefield: [Dragon, "Island", "Vorinclex, Monstrous Raider"]),
            new Seat(), new Seat(), new Seat()).Facade;

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static string Fingerprint(GameFacade facade) =>
        StateFingerprint.Of(facade.Game.Players, facade.Game.Services.Stack, facade.Game.Services.Triggers.PendingCount,
            includeStackIdentity: true);

    private static GameCommand Continue(GameFacade facade, PromptDto prompt) =>
        prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
            : SnapshotReplayTests.NextCommand(facade, prompt);
}
