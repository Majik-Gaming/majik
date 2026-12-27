using System.Text.Json;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Game;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class TurnScopedTriggerInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task SaveAndReplayBeforeAndAfterTheFiringGoesOnTheStack(int seats)
    {
        const int seed = 104;
        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        var table = Position();
        using var live = table.Facade;
        var setup = table.In(table.Alice, ZoneType.Hand, "Glimpse of Nature");
        var bears = table.In(table.Alice, ZoneType.Hand, "Grizzly Bears");
        GameSnapshot? waiting = null, stacked = null;
        string? waitingState = null, stackedState = null;
        Guid? triggerId = null;
        await table.RunAsync(prompt =>
        {
            if (live.LiveStack.Top is RepeatingDelayedTriggeredAbility firing && stacked is null)
            {
                stacked = live.SaveSnapshot();
                stackedState = Fingerprint(live);
                triggerId = firing.Id;
            }
            if (prompt.LegalActions?.CastableCardIds.Contains(setup.InstanceId) == true) return LiveTable.Cast(setup);
            if (prompt.LegalActions?.CastableCardIds.Contains(bears.InstanceId) != true || setup.Zone != ZoneType.Graveyard)
                return null;
            waiting = live.SaveSnapshot();
            waitingState = Fingerprint(live);
            return LiveTable.Cast(bears);
        });

        Assert.Empty(table.Problems);
        Assert.NotNull(waiting);
        Assert.NotNull(stacked);
        using var restoredWaiting = await Replay(waiting);
        Assert.Equal(waitingState, Fingerprint(restoredWaiting));
        Assert.Single(restoredWaiting.Triggers.WaitingOrDelayed.OfType<RepeatingDelayedTriggeredAbility>());

        using var restoredStacked = await Replay(stacked);
        Assert.Equal(stackedState, Fingerprint(restoredStacked));
        Assert.Equal(triggerId, Assert.IsType<RepeatingDelayedTriggeredAbility>(restoredStacked.LiveStack.Top).Id);

        using var finished = await Replay(live.SaveSnapshot());
        Assert.Equal(Fingerprint(live), Fingerprint(finished));

        LiveTable Position()
        {
            var alice = new Seat(Hand: ["Glimpse of Nature", "Grizzly Bears"], Battlefield: ["Forest", "Forest", "Forest"]);
            var position = seats == 2 ? LiveTable.Create(alice, new Seat())
                : LiveTable.Create(alice, new Seat(), new Seat(), new Seat());
            position.KeepOpeningHands = true;
            position.Seed = seed;
            return position;
        }

        async Task<GameFacade> Replay(GameSnapshot snapshot)
        {
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            var json = JsonSerializer.Serialize(snapshot);
            return await GameFacade.FromSnapshot(JsonSerializer.Deserialize<GameSnapshot>(json)!, () => Position().Facade)
                .WaitAsync(HangGuard.Bound);
        }

        static string Fingerprint(GameFacade facade) => StateFingerprint.Of(facade.Seats, facade.LiveStack,
            facade.Triggers.PendingCount, includeStackIdentity: true);
    }
}
