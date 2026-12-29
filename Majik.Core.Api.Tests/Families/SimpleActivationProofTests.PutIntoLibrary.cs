using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SimpleActivationProofTests
{
    private const string PutIntoLibrary = PutIntoLibraryRow.Partition;

    [Fact, ProvesFamily(FamilyId, Scenario.Baseline, Partition = PutIntoLibrary)]
    public async Task PutIntoLibrary_Baseline()
    {
        var runner = ProofRunner.For(Proof);
        var cases = runner.Cases.Cast<LineReading>().Where(line => Family.PartitionOf(line) == PutIntoLibrary).ToArray();
        Assert.NotEmpty(cases);
        foreach (var line in cases) await runner.Baseline(line);
    }

    [Fact, ProvesFamily(FamilyId, Scenario.ControlChange, Partition = PutIntoLibrary)]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task PutIntoLibrary_ControlChange() => Sweep(PutIntoLibrary, Variant.ControlChange);

    [Fact, ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = PutIntoLibrary)]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task PutIntoLibrary_Multiplayer() => Sweep(PutIntoLibrary, Variant.ThreeSeats);

    [Fact, ProvesFamily(FamilyId, Scenario.Copy, Partition = PutIntoLibrary)]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task PutIntoLibrary_Copy() => Sweep(PutIntoLibrary, Variant.Copy);

    [Fact, ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = PutIntoLibrary)]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task PutIntoLibrary_SourceLeaves() => Proof.Sweep(PutIntoLibrary, Variant.Plain, (name, _) => Changed(name, "leave"), output);
}
