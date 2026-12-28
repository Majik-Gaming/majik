using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Api.Tests.DeckCardBehaviour;

public sealed class GraveyardReturnReadAheadInAGameTests
{
    [Theory]
    [InlineData("Faith's Reward", 2)]
    [InlineData("Faith's Reward", 4)]
    [InlineData("Second Sunrise", 2)]
    [InlineData("Second Sunrise", 4)]
    public async Task AReturningSagaAsksForItsChapter(string route, int seats)
    {
        const string sagaName = "The Elder Dragon War";
        var alice = new Seat(Hand: ["Disenchant", route], Battlefield: [sagaName, "Plains", "Plains", "Plains", "Plains", "Plains", "Plains"]);
        var table = seats == 2 ? LiveTable.Create(alice, new Seat()) : LiveTable.Create(alice, new Seat(), new Seat(), new Seat());
        var saga = (Permanent)table.In(table.Alice, ZoneType.Battlefield, sagaName);
        table.PreferTargets.Add(saga.InstanceId);
        table.ModeAnswer = 1;

        await table.RunAsync(table.InMain(
            () => LiveTable.Cast(table.In(table.Alice, ZoneType.Hand, "Disenchant")),
            () =>
            {
                saga.Zone.Should().Be(ZoneType.Graveyard);
                return LiveTable.Cast(table.In(table.Alice, ZoneType.Hand, route));
            }));

        table.Problems.Should().BeEmpty();
        table.Prompts.Should().ContainSingle(prompt => (prompt.Label ?? "").Contains("Read ahead", StringComparison.Ordinal))
            .Which.PlayerId.Should().Be(table.Alice.Id);
        saga.Zone.Should().Be(ZoneType.Battlefield);
        saga.SagaState!.LoreCounters.Should().Be(2, "chapter II was chosen (CR 702.155a)");
    }
}
