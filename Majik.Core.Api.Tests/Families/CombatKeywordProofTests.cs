using FluentAssertions;
using Majik.Core.CardText;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class CombatKeywordProofTests(ITestOutputHelper output)
{
    private const string FamilyId = "line.combat-keyword";

    public static TheoryData<string> Readings()
    {
        var data = new TheoryData<string>();
        foreach (var reading in new CombatKeywordProof().PoolReadings) data.Add(reading.Parameters);
        return data;
    }

    [Theory]
    [MemberData(nameof(Readings))]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = "flying")]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = "reach")]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = "vigilance")]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = "haste")]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = "lifelink")]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = "trample")]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = "deathtouch")]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = "first strike")]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = "double strike")]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = "menace")]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = "defender")]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = "indestructible")]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = "hexproof")]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = "battle cry")]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = "shadow")]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = "horsemanship")]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = "skulk")]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = "flanking")]
    public Task Baseline_EveryPrintedCombatKeywordList(string parameters) =>
        Measure("Baseline", () => ProofRunner.For(new CombatKeywordProof()).Baseline(new LineReading("combat-keyword", parameters)));

    [Fact]
    public void EveryPrintedReadingHasAPartition()
    {
        var family = FamilyRegistry.Audited.Single(f => f.Id == FamilyId);
        var runner = family.Proof!;
        var readings = runner.Cases;
        readings.Should().BeEquivalentTo(runner.PrintedReadings);
        readings.Select(runner.PartitionOf).Distinct().Should().BeEquivalentTo(family.Info.PartitionsOrDefault);
        family.Info.PartitionsOrDefault.Should().BeEquivalentTo(CombatKeywordFamily.Keywords);
    }

    private async Task Measure(string label, Func<Task> run)
    {
        var allocated = GC.GetTotalAllocatedBytes(precise: true);
        await Benchmark.OnceAsync(TimeSpan.FromSeconds(30), run);
        output.WriteLine($"{label}: {GC.GetTotalAllocatedBytes(precise: true) - allocated} allocated bytes");
    }
}
