using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class BecomesTappedInAGameTests
{
    // CR 603.7, 702.155a. The delayed return asks the owner for a chapter as the Saga enters.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ADelayedReturnAsksTheSagaOwnerForItsReadAheadChapter(int seats)
    {
        const string vanisher = "Mistmeadow Vanisher";
        const string war = "The Elder Dragon War";
        var alice = new Seat(Battlefield: [vanisher]);
        var bob = new Seat(Battlefield: [war]);
        var table = seats == 2 ? LiveTable.Create(alice, bob) : LiveTable.Create(alice, bob, new Seat(), new Seat());
        using var live = table.Facade;
        var saga = (Permanent)table.In(table.Bob, ZoneType.Battlefield, war);
        var original = saga.Ref;
        table.ModeAnswer = 1;
        table.PreferTargets.Add(saga.InstanceId);
        table.Attack.Add(table.In(table.Alice, ZoneType.Battlefield, vanisher).InstanceId);

        await table.RunAsync(_ => null, maxTurns: 1);

        Assert.Empty(table.Problems);
        var returned = Assert.IsAssignableFrom<Permanent>(table.In(table.Bob, ZoneType.Battlefield, war));
        Assert.NotEqual(original, returned.Ref);
        Assert.Same(table.Bob, returned.Controller);
        Assert.Equal(2, returned.SagaState!.LoreCounters);
    }
}
