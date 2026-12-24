using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class DelayedCombatExileReplayTests
{
    [Theory]
    [InlineData("Geist of Saint Traft", "Angel Token")]
    [InlineData("Kari Zev, Skyship Raider", "Ragavan")]
    public async Task ReplayRestoresTheDelayedRegistrationAndExilesTheSameToken(string card, string token)
    {
        const int seed = 5112;
        using var stop = new CancellationTokenSource();
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var livePrompts = Channel.CreateUnbounded<PromptDto>();
        using var liveSub = live.SubscribePrompts(p => livePrompts.Writer.TryWrite(p));
        var liveExiles = new List<ObjectRef>();
        ObserveExile(live, liveExiles);
        try
        {
            await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed), ct: stop.Token);
            var prompt = await Next(livePrompts);
            while (live.CurrentPhase != StepStateType.DeclareBlockers)
                prompt = await Answer(live, livePrompts, prompt);
            var expected = Registration(live);
            var saved = live.SaveSnapshot();

            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            var replayExiles = new List<ObjectRef>();
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            using var replay = await GameFacade.FromSnapshot(saved, Position, facade =>
            {
                ObserveExile(facade, replayExiles);
                facade.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p));
            }, ct: stop.Token).WaitAsync(HangGuard.Bound);
            var resumed = await Next(replayPrompts);
            while (replayPrompts.Reader.TryRead(out var later)) resumed = later;
            Assert.Equal(expected, Registration(replay));

            await AdvancePastCombat(live, livePrompts, prompt);
            await AdvancePastCombat(replay, replayPrompts, resumed);
            Assert.Equal(expected.Token, Assert.Single(liveExiles));
            Assert.Equal(expected.Token, Assert.Single(replayExiles));
        }
        finally
        {
            await stop.CancelAsync();
        }

        GameFacade Position() => LiveTable.Create(new Seat(Battlefield: [card]), new Seat()).Facade;

        (int? Slot, ObjectRef? Source, ObjectRef Token) Registration(GameFacade facade)
        {
            var delayed = Assert.Single(facade.Triggers.Registered.OfType<DelayedTriggeredAbility>());
            var tracked = Assert.Single(delayed.About.Named);
            Assert.Equal(token, tracked.Current?.Name);
            return (delayed.ReplayTriggerSlot, delayed.CreationSource.Object, tracked.Ref);
        }

        void ObserveExile(GameFacade facade, List<ObjectRef> exits) => facade.EventBus.Subscribe<CardMovedEvent>(e =>
        {
            if (e is { ToZone: ZoneType.Exile, ObjectThatLeft: { } before } && e.Card.Name == token) exits.Add(before);
        });
    }

    private static Task<PromptDto> Next(Channel<PromptDto> prompts) =>
        prompts.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade facade, Channel<PromptDto> prompts, PromptDto prompt)
    {
        var command = SnapshotReplayTests.NextCommand(facade, prompt);
        await facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(prompts);
    }

    private static async Task AdvancePastCombat(GameFacade facade, Channel<PromptDto> prompts, PromptDto prompt)
    {
        while (facade.CurrentPhase != StepStateType.PostCombatMain)
            prompt = await Answer(facade, prompts, prompt);
    }
}
