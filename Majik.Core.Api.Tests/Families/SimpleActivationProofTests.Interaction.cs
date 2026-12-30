using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SimpleActivationProofTests
{
    private const string CounterStack = CounterInstructionRow.Partition;
    private const string PreventCombat = PreventCombatDamageRow.Partition;

    [Theory, InlineData(CounterStack), InlineData(PreventCombat)]
    public void ActivatedInteractionMutantsChangeEveryReading(string partition)
    {
        var readings = Proof.PoolReadings.Where(reading => Family.PartitionOf(reading) == partition).ToArray();
        Assert.NotEmpty(readings);
        foreach (var reading in readings)
        {
            var mutants = Proof.Mutations(reading).ToArray();
            Assert.DoesNotContain(reading, mutants);
            var original = Family.From(reading)!;
            Assert.Contains(mutants, mutant => Family.From(mutant) is { } frame && frame.Costs.Equals(original.Costs)
                && (!Equals(frame.Effect, original.Effect) || !frame.Targets.Equals(original.Targets)));
        }
    }

    [Theory, InlineData(CounterStack), InlineData(PreventCombat)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = CounterStack)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = PreventCombat)]
    public async Task ActivatedInteraction_Baseline(string partition)
    {
        var runner = ProofRunner.For(Proof);
        var readings = runner.Cases.Cast<LineReading>().Where(line => Family.PartitionOf(line) == partition).ToArray();
        Assert.NotEmpty(readings);
        foreach (var line in readings) await runner.Baseline(line);
    }

    [Theory, InlineData(CounterStack), InlineData(PreventCombat)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = CounterStack)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = PreventCombat)]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task ActivatedInteraction_ControlChange(string partition) => Sweep(partition, Variant.ControlChange);

    [Theory, InlineData(CounterStack), InlineData(PreventCombat)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = CounterStack)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = PreventCombat)]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task ActivatedInteraction_Multiplayer(string partition) => Sweep(partition, Variant.ThreeSeats);

    [Theory, InlineData(CounterStack), InlineData(PreventCombat)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = CounterStack)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = PreventCombat)]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task ActivatedInteraction_Copy(string partition) => Sweep(partition, Variant.Copy);

    [Theory, InlineData(CounterStack), InlineData(PreventCombat)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = CounterStack)]
    [ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = PreventCombat)]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task ActivatedInteraction_SourceLeaves(string partition) =>
        Proof.Sweep(partition, Variant.Plain, (name, _) => Changed(name, "leave"), output);

    [Fact, ProvesFamily(FamilyId, Scenario.Replacement, Partition = CounterStack)]
    [ProvesFamily(FamilyId, Scenario.Replacement, Partition = PreventCombat)]
    public async Task ActivatedInteraction_Replacement()
    {
        await ActivatedInteractionGames.CounteredSpellReachesExile();
        await ActivatedInteractionGames.FogCoversCombatUntilCleanup();
    }
}
