using System.Text.Json;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class GraveyardConditionReplayTests
{
    private const string Bridge = "Bridge from Below";

    [Theory]
    [InlineData(2, true)]
    [InlineData(2, false)]
    [InlineData(4, true)]
    [InlineData(4, false)]
    public async Task SavedAfterTheReturnTheOldTriggerStillFails(int seats, bool mine)
    {
        LiveTable Build()
        {
            // Empty by the first main phase. The starting player draws on turn one in multiplayer.
            var alice = new Seat(Hand: ["Endurance"], Graveyard: [Bridge], Wastes: seats == 2 ? 7 : 8,
                Battlefield: mine ? ["Forest", "Forest", "Forest", "Grizzly Bears"] : ["Forest", "Forest", "Forest"]);
            var bob = new Seat(Hand: ["Murder", "Thought Scour"],
                Battlefield: mine ? ["Swamp", "Swamp", "Swamp", "Island"] : ["Swamp", "Swamp", "Swamp", "Island", "Grizzly Bears"]);
            return seats == 2 ? LiveTable.Create(alice, bob) : LiveTable.Create(alice, bob, new Seat(), new Seat());
        }

        var table = Build();
        using var live = table.Facade;
        table.KeepOpeningHands = true;
        var bridge = (Card)table.In(table.Alice, ZoneType.Graveyard, Bridge);
        var original = bridge.Ref;
        var murder = table.In(table.Bob, ZoneType.Hand, "Murder");
        var endurance = table.In(table.Alice, ZoneType.Hand, "Endurance");
        var scour = table.In(table.Bob, ZoneType.Hand, "Thought Scour");
        table.TargetOrder.Enqueue(table.In(mine ? table.Alice : table.Bob, ZoneType.Battlefield, "Grizzly Bears").InstanceId);
        table.TargetOrder.Enqueue(table.Alice.Id);
        table.TargetOrder.Enqueue(table.Alice.Id);

        GameSnapshot? saved = null;
        var failures = 0;
        live.EventBus.Subscribe<TriggeredAbilityCounteredEvent>(_ => failures++);
        table.Observe = prompt =>
        {
            if (saved is null && prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand)) && table.StackCount == 1
                && bridge.Zone == ZoneType.Graveyard && bridge.Ref != original && scour.Zone == ZoneType.Graveyard)
                saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()));
        };
        await table.RunAsync(
            _ => table.StackCount == 1 && murder.Zone == ZoneType.Graveyard && endurance.Zone == ZoneType.Hand
                ? LiveTable.Cast(endurance) : null,
            prompt =>
            {
                if (prompt.PlayerId != table.Bob.Id) return null;
                if (murder.Zone == ZoneType.Hand && table.IsMain) return LiveTable.Cast(murder);
                return table.StackCount == 1 && bridge.Zone == ZoneType.Library && scour.Zone == ZoneType.Hand
                    ? LiveTable.Cast(scour) : null;
            });
        Assert.Empty(table.Problems);
        Assert.NotNull(saved);
        Assert.Equal(1, failures);
        Check(live);

        using var replay = await GameFacade.FromSnapshot(saved, () => Build().Facade).WaitAsync(HangGuard.Bound);
        var firing = Assert.IsType<TriggeredAbility>(Assert.Single(replay.LiveStack.GetAll()));
        var source = Assert.IsAssignableFrom<Card>(firing.Source);
        Assert.Equal(ZoneType.Graveyard, source.Zone);
        Assert.NotNull(firing.SourceObject);
        Assert.NotEqual(source.Ref, firing.SourceObject);
        var replayFailures = 0;
        replay.EventBus.Subscribe<TriggeredAbilityCounteredEvent>(_ => replayFailures++);
        for (var i = 0; i < seats && replay.LiveStack.Count > 0; ++i)
        {
            var seat = replay.Seats.Single(p => replay.RemoteAgentOf(p.Id).HasPending);
            await replay.SubmitAsync(new PassPriorityCommand { PlayerId = seat.Id }).WaitAsync(HangGuard.Bound);
        }
        Assert.Empty(replay.LiveStack.GetAll());
        Assert.Equal(1, replayFailures);
        Check(replay);

        static void Check(GameFacade game)
        {
            Assert.Contains(game.Alice.Zones.Graveyard.CardsView, c => c.Name == Bridge);
            Assert.DoesNotContain(game.Alice.Zones.Battlefield.CardsView, c => c.Name == "Zombie Token");
        }
    }
}
