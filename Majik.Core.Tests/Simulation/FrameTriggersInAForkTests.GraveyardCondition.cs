using Majik.Core.Abilities;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Simulation;

public sealed partial class FrameTriggersInAForkTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DescendRechecksTheGraveyardOfTheGameThatResolvesTheTrigger(int seats)
    {
        using var live = new TestGame(carol: seats == 4 ? new TestSeat() : null, dave: seats == 4 ? new TestSeat() : null);
        var target = live.Place(live.Alice, "Grizzly Bears", ZoneType.Graveyard);
        live.Place(live.Alice, "Forest", ZoneType.Graveyard);
        live.Place(live.Alice, "Swamp", ZoneType.Graveyard);
        var fourth = live.Place(live.Alice, "Island", ZoneType.Graveyard);
        live.Script(live.Alice).QueueTargets([target]);
        var coati = live.Enter(live.Alice, "Coati Scavenger");
        await StackAsync(live);
        Assert.IsType<TriggeredAbility>(live.Services.Stack.Top);

        var fork = Copy(live.Game, supplied: true);
        Assert.True(fork.State.IsComplete);
        using (fork.Game.EnterScope())
            fork.Game.Services.Zones.MoveCard(fork.State.CardMap[fourth.InstanceId], ZoneType.Graveyard, ZoneType.Exile);
        await DriveAsync(fork);
        Assert.Equal(ZoneType.Graveyard, fork.State.CardMap[target.InstanceId].Zone);
        Assert.Equal(ZoneType.Graveyard, fourth.Zone);

        live.Leave(coati, ZoneType.Exile);
        await DriveAsync(live);
        Assert.Equal(ZoneType.Hand, target.Zone);
    }
}
