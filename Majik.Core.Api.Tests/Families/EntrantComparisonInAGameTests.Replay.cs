using System.Text.Json;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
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
        LiveTable Build()
        {
            var first = new Seat(Hand: ["Grizzly Bears"], Battlefield: ["Forest", "Forest", "Cloudfin Raptor"]);
            var table = seats == 2 ? LiveTable.Create(first, new Seat()) : LiveTable.Create(first, new Seat(), new Seat(), new Seat());
            table.KeepOpeningHands = true;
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
}
