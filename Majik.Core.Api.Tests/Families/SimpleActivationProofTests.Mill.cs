using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SimpleActivationProofTests
{
    private const string PlayersMill = "players-mill";

    [Fact, ProvesFamily(FamilyId, Scenario.Baseline, Partition = PlayersMill)]
    public async Task PlayersMill_Baseline()
    {
        var runner = ProofRunner.For(Proof);
        var cases = runner.Cases.Cast<LineReading>().Where(line => Family.PartitionOf(line) == PlayersMill).ToArray();
        Assert.NotEmpty(cases);
        foreach (var line in cases) await runner.Baseline(line);
    }

    [Fact, ProvesFamily(FamilyId, Scenario.ControlChange, Partition = PlayersMill)]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task PlayersMill_ControlChange() => Sweep(PlayersMill, Variant.ControlChange);

    [Fact, ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = PlayersMill)]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task PlayersMill_Multiplayer() => Sweep(PlayersMill, Variant.ThreeSeats);

    [Fact, ProvesFamily(FamilyId, Scenario.Copy, Partition = PlayersMill)]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task PlayersMill_Copy() => Sweep(PlayersMill, Variant.Copy);

    [Fact, ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = PlayersMill)]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task PlayersMill_SourceLeaves() => Proof.Sweep(PlayersMill, Variant.Plain, (name, _) => Changed(name, "leave"), output);

    [Fact, ProvesFamily(FamilyId, Scenario.Replacement, Partition = PlayersMill)]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task PlayersMill_Replacement() => Proof.Sweep(PlayersMill, Variant.Plain, Replaced, output);
}
