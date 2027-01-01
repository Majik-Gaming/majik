using Majik.Core.Abilities;
using Majik.Core.Cards;
using Spell = Majik.Core.Spells.Spell;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.Simulation;

public sealed class CardsByNameForkTests
{
    [Fact]
    public async Task AetherBurstCarriesTheAnnouncedMaximumIntoAForkAfterTheGraveyardChanges()
    {
        using var live = new TestGame(carol: new(), dave: new());
        var you = live.Alice;
        var foe = live.Bob;
        var first = live.Place(foe, "Grizzly Bears");
        var second = live.Place(foe, "Hill Giant");
        var matching = live.Place(live.Players[3], "Aether Burst", ZoneType.Graveyard);
        var spell = live.Place(you, "Aether Burst", ZoneType.Hand);
        live.AddMana(you, "1U");
        live.Script(you).QueueTargets([first, second]);
        Assert.True(await live.CastAsync(you, spell));

        var context = ResolutionContext.For(you, null, null, chosenTargets: null);
        await live.Services.Zones.MoveCardAsync(matching, ZoneType.Graveyard, ZoneType.Exile, context);
        var fork = StackForkKnownGapsTests.Fork(live.Game);

        Assert.Empty(fork.State.StackCopyIssues);
        var stack = Assert.IsType<Spell>(fork.Game.Services.Stack.Top);
        Assert.Equal(2, Assert.Single(stack.RetargetRequests!)!.MaxTargets);
        Assert.Equal(new[] { fork.State.CardMap[first.InstanceId], fork.State.CardMap[second.InstanceId] },
            stack.ChosenTargets.Cast<ICard>());
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();
        Assert.Equal(ZoneType.Hand, fork.State.CardMap[first.InstanceId].Zone);
        Assert.Equal(ZoneType.Hand, fork.State.CardMap[second.InstanceId].Zone);
        Assert.Equal(ZoneType.Battlefield, first.Zone);
        await live.ResolveAsync();
        Assert.Equal(ZoneType.Hand, first.Zone);
        Assert.Equal(ZoneType.Hand, second.Zone);
    }
}
