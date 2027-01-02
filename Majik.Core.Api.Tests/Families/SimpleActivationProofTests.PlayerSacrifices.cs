using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SimpleActivationProofTests
{
    private const string PlayerSacrifices = "player-sacrifices";

    [Fact, ProvesFamily(FamilyId, Scenario.Baseline, Partition = PlayerSacrifices)]
    public async Task PlayerSacrifices_Baseline()
    {
        var runner = ProofRunner.For(Proof);
        var cases = runner.Cases.Cast<LineReading>().Where(line => Family.PartitionOf(line) == PlayerSacrifices).ToArray();
        Assert.NotEmpty(cases);
        foreach (var line in cases) await runner.Baseline(line);
    }

    [Fact, ProvesFamily(FamilyId, Scenario.ControlChange, Partition = PlayerSacrifices)]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task PlayerSacrifices_ControlChange() => Sweep(PlayerSacrifices, Variant.ControlChange);

    [Fact, ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = PlayerSacrifices)]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task PlayerSacrifices_Multiplayer() => Sweep(PlayerSacrifices, Variant.ThreeSeats);

    [Fact, ProvesFamily(FamilyId, Scenario.Copy, Partition = PlayerSacrifices)]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task PlayerSacrifices_Copy() => Sweep(PlayerSacrifices, Variant.Copy);

    [Fact, ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = PlayerSacrifices)]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task PlayerSacrifices_SourceLeaves() => Proof.Sweep(PlayerSacrifices, Variant.Plain, (name, _) => Changed(name, "leave"), output);

    [Fact, ProvesFamily(FamilyId, Scenario.Replacement, Partition = PlayerSacrifices)]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task PlayerSacrifices_Replacement() => Proof.Sweep(PlayerSacrifices, Variant.Plain, Replaced, output);
}
