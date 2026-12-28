using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class LinkedCreatureReturnInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AStackedHitReturnsTheSameObjectsAfterSaveAndReplay(int seats)
    {
        const int seed = 113;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        var source = Assert.Single(live.Alice.Zones.Battlefield.CardsView);
        var offer = await Next(prompts);
        while (live.LiveStack.Top is not TriggeredAbility)
        {
            var command = offer.AttackOptions?.Any(option => option.AttackerId == source.InstanceId) == true
                ? new DeclareAttackersCommand([new(source.InstanceId, live.Bob.Id)])
                : SnapshotReplayTests.NextCommand(live, offer);
            offer = await Answer(live, prompts, offer, command);
        }

        var before = Fingerprint(live);
        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var restored = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            facade => facade.SubscribePrompts(prompt => restored.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var resumed = await Next(restored);
        while (restored.Reader.TryRead(out var newer)) resumed = newer;
        var hit = Assert.IsType<TriggeredAbility>(live.LiveStack.Top);
        var replayHit = Assert.IsType<TriggeredAbility>(replay.LiveStack.Top);
        Assert.Equal((hit.Id, hit.SourceObject, hit.TriggeringPlayer?.Id),
            (replayHit.Id, replayHit.SourceObject, replayHit.TriggeringPlayer?.Id));
        Assert.Equal(offer.ExpectedKinds, resumed.ExpectedKinds);
        var replayEnd = await Finish(replay, restored, resumed);
        Assert.Equal(before, Fingerprint(live));
        var liveEnd = await Finish(live, prompts, offer);
        Assert.Equal(liveEnd.Fingerprint, replayEnd.Fingerprint);
        Assert.Equal(liveEnd.Moved, replayEnd.Moved);

        GameFacade Position()
        {
            var players = Enumerable.Repeat(new Seat(), seats).ToArray();
            players[0] = new Seat(Battlefield: [Ship]);
            var facade = LiveTable.CreateWithRepository(EmbeddedCardRepository.Shared, players).Facade;
            using var scope = facade.Game.EnterScope();
            var ship = Assert.IsAssignableFrom<Permanent>(Assert.Single(facade.Alice.Zones.Battlefield.CardsView));
            ShipReady(ship);
            var cards = new[] { "Hill Giant", "Grizzly Bears" };
            foreach (var name in cards)
            {
                var card = NamedCardFactory.Create(name, facade.Alice);
                StartingPosition.Put(facade, facade.Alice, card, ZoneType.Exile);
                ship.RecordExiledBy(ship.Ref, card);
            }
            return facade;
        }

        static Task<PromptDto> Next(Channel<PromptDto> queue) => queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

        static async Task<PromptDto> Answer(GameFacade facade, Channel<PromptDto> queue, PromptDto prompt, GameCommand command)
        {
            await facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            return await Next(queue);
        }

        static string Fingerprint(GameFacade facade) =>
            StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount, includeStackIdentity: true);

        static async Task<(string Fingerprint, ObjectRef[] Moved)> Finish(GameFacade facade, Channel<PromptDto> queue, PromptDto prompt)
        {
            var moved = new List<ObjectRef>();
            facade.EventBus.Subscribe<CardMovedEvent>(move =>
            {
                if (move.FromZone == ZoneType.Exile && move.ToZone == ZoneType.Battlefield && move.Card is Card card)
                    moved.Add(card.Ref);
            });
            while (facade.LiveStack.Count > 0)
                prompt = await Answer(facade, queue, prompt, new PassPriorityCommand());
            Assert.Equal(2, moved.Count);
            Assert.Empty(facade.Alice.Zones.Exile.CardsView);
            return (Fingerprint(facade), [.. moved]);
        }
    }
}
