using System.Text.Json;
using System.Threading.Channels;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class TokensPerPlacedCounterInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SavingAtTheSecondCastRestoresTheSameMarkerAndTokenBatch(int seats)
    {
        const int seed = 350919877;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var subscription = live.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await live.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));

        var at = await Next(prompts);
        while (!live.LiveStack.GetAll().OfType<TriggeredAbility>().Any(firing => firing.Source is Permanent { Name: Heart }))
        {
            var cast = at.PlayerId == live.Alice.Id ? at.LegalActions?.CastOptions?.FirstOrDefault() : null;
            var command = cast is not null ? new CastSpellCommand(cast.CardInstanceId, [], null, null, cast.Id)
                : at.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : SnapshotReplayTests.NextCommand(live, at);
            at = await Answer(live, prompts, at, command);
        }

        var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
        var restoredPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(saved, Position,
            facade => facade.SubscribePrompts(prompt => restoredPrompts.Writer.TryWrite(prompt))).WaitAsync(HangGuard.Bound);
        var restoredAt = await Next(restoredPrompts);
        while (restoredPrompts.Reader.TryRead(out var newer)) restoredAt = newer;
        Assert.Equal(at.PlayerId, restoredAt.PlayerId);
        Assert.Equal(at.ExpectedKinds, restoredAt.ExpectedKinds);
        Assert.Equal(live.LiveStack.GetEntryIds(), replay.LiveStack.GetEntryIds());

        var original = await Resolve(live, prompts, at);
        var restored = await Resolve(replay, restoredPrompts, restoredAt);
        Assert.Equal(original.Fingerprint, restored.Fingerprint);
        Assert.Equal(original.TokenMoves, restored.TokenMoves);

        GameFacade Position()
        {
            var alice = new Seat(Hand: ["Revitalize", "Revitalize"],
                Battlefield: [Heart, "Plains", "Plains", "Plains", "Plains"]);
            var fixture = seats == 2 ? LiveTable.Create(alice, new Seat()) : LiveTable.Create(alice, new Seat(), new Seat(), new Seat());
            var source = (Permanent)fixture.Facade.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == Heart);
            using var scope = fixture.Facade.Game.EnterScope();
            source.Counters.Add(CounterType.Rally);
            return fixture.Facade;
        }
    }

    private static async Task<(string Fingerprint, Guid[] TokenMoves)> Resolve(GameFacade facade, Channel<PromptDto> queue,
        PromptDto at)
    {
        var tokenMoves = new List<Guid>();
        facade.Game.Services.EventBus.Subscribe<CardMovedEvent>(move =>
        {
            if (move.Card.Name == "Monk Token" && move.ToZone == ZoneType.Battlefield) tokenMoves.Add(move.Card.InstanceId);
        });
        while (!facade.LiveStack.IsEmpty) at = await Answer(facade, queue, at, new PassPriorityCommand());

        var source = (Permanent)facade.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == Heart);
        Assert.Equal(2, source.Counters.Count(CounterType.Rally));
        Assert.Equal(2, tokenMoves.Count);
        Assert.Equal(2, Tokens(facade.Alice).Length);
        return (StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount), [.. tokenMoves]);
    }

    private static Task<PromptDto> Next(Channel<PromptDto> queue) =>
        queue.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static async Task<PromptDto> Answer(GameFacade facade, Channel<PromptDto> queue, PromptDto prompt, GameCommand command)
    {
        await facade.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        return await Next(queue);
    }
}
