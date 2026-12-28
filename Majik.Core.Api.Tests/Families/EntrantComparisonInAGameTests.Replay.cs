using System.Text.Json;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class EntrantComparisonInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AReplayedPendingEvolveRetainsItsEntrantAndResolution(int seats)
    {
        const int seed = 2604;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));

        LiveTable Build()
        {
            var first = new Seat(Hand: ["Grizzly Bears"], Battlefield: ["Forest", "Forest", "Cloudfin Raptor"]);
            var table = seats == 2 ? LiveTable.Create(first, new Seat()) : LiveTable.Create(first, new Seat(), new Seat(), new Seat());
            table.KeepOpeningHands = true;
            table.Seed = seed;
            return table;
        }

        var live = Build();
        var entrant = live.In(live.Alice, ZoneType.Hand, "Grizzly Bears");
        GameSnapshot? snapshot = null;
        string? waiting = null;
        string? finished = null;
        ObjectRef? named = null;
        live.CancelPrompt = _ =>
        {
            if (snapshot is null && live.Facade.LiveStack.GetAll().OfType<TriggeredAbility>()
                .FirstOrDefault(ability => ability.KeywordName == "Evolve") is { } firing)
            {
                named = firing.TriggeringObject?.Object;
                waiting = Fingerprint(live.Facade);
                snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.Facade.SaveSnapshot()));
            }
            if (snapshot is not null && live.Facade.LiveStack.Count == 0)
                finished ??= Fingerprint(live.Facade);
            return false;
        };

        await live.RunAsync(live.InMain(() => LiveTable.Cast(entrant)));
        Assert.Empty(live.Problems);
        Assert.NotNull(snapshot);

        using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var replay = await GameFacade.FromSnapshot(snapshot, () => Build().Facade).WaitAsync(HangGuard.Bound);
        var restored = Assert.Single(replay.LiveStack.GetAll().OfType<TriggeredAbility>());
        Assert.Equal(named!.Value.Incarnation, restored.TriggeringObject!.Object.Incarnation);
        Assert.Equal(waiting, Fingerprint(replay));
        while (replay.LiveStack.Count > 0)
        {
            var seat = replay.Seats.First(player => replay.RemoteAgentOf(player.Id).HasPending);
            await replay.SubmitAsync(new PassPriorityCommand { PlayerId = seat.Id }).WaitAsync(HangGuard.Bound);
        }

        var raptor = Assert.IsType<Creature>(replay.Alice.Zones.Battlefield.CardsView.Single(card => card.Name == "Cloudfin Raptor"));
        Assert.Equal(1, Counters(raptor));
        Assert.Equal(finished, Fingerprint(replay));
    }

    private static string Fingerprint(GameFacade facade) =>
        StateFingerprint.Of(facade.Seats, facade.LiveStack, facade.Triggers.PendingCount);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheEntrantsOwnerCanLeaveDuringOrderingOrBeforeResolution(bool onStack)
    {
        var table = LiveTable.Create(new Seat(Battlefield: ["Cloudfin Raptor", "Experiment One"]),
            new Seat(Graveyard: ["Hill Giant"]), new Seat(), new Seat());
        table.KeepOpeningHands = true;
        using var game = table.Facade;
        var entrant = table.In(table.Bob, ZoneType.Graveyard, "Hill Giant");
        game.Zones.MoveCard(entrant, ZoneType.Graveyard, ZoneType.Battlefield, table.Alice);
        Task? departure = null;
        table.OrderAnswer = ordering =>
        {
            Assert.Equal(table.Alice.Id, ordering.PlayerId);
            var ids = ordering.TriggerOptions!.Select(option => option.TriggerId).ToArray();
            Assert.Equal(2, ids.Length);
            return new OrderTriggersCommand(ids);
        };
        table.CancelPrompt = prompt =>
        {
            if (departure is not null) return false;
            if (onStack ? game.LiveStack.Count != 2 || !prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))
                : !prompt.ExpectedKinds.Contains(nameof(OrderTriggersCommand))) return false;
            departure = game.ConcedeAsync(table.Bob.Id);
            // The departure withdraws this prompt and issues a new one for the remaining seats.
            return true;
        };

        await table.RunAsync(_ => null);
        Assert.Empty(table.Problems);
        await Assert.IsAssignableFrom<Task>(departure).WaitAsync(HangGuard.Bound);
        Assert.True(table.Bob.HasLost);
        foreach (var name in new[] { "Cloudfin Raptor", "Experiment One" })
            Assert.Equal(1, Counters((Permanent)table.In(table.Alice, ZoneType.Battlefield, name)));
    }
}
