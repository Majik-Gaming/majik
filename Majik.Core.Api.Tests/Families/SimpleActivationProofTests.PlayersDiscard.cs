using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SimpleActivationProofTests
{
    private const string PlayersDiscard = "players-discard";

    [Fact, ProvesFamily(FamilyId, Scenario.Baseline, Partition = PlayersDiscard)]
    public async Task PlayersDiscard_Baseline()
    {
        var runner = ProofRunner.For(Proof);
        var cases = runner.Cases.Cast<LineReading>().Where(line => Family.PartitionOf(line) == PlayersDiscard).ToArray();
        Assert.NotEmpty(cases);
        foreach (var line in cases) await runner.Baseline(line);
    }

    [Fact, ProvesFamily(FamilyId, Scenario.ControlChange, Partition = PlayersDiscard)]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task PlayersDiscard_ControlChange() => Sweep(PlayersDiscard, Variant.ControlChange);

    [Fact, ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = PlayersDiscard)]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task PlayersDiscard_Multiplayer() => Sweep(PlayersDiscard, Variant.ThreeSeats);

    [Fact, ProvesFamily(FamilyId, Scenario.Copy, Partition = PlayersDiscard)]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task PlayersDiscard_Copy() => Sweep(PlayersDiscard, Variant.Copy);

    [Fact, ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = PlayersDiscard)]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task PlayersDiscard_SourceLeaves() => Proof.Sweep(PlayersDiscard, Variant.Plain, (name, _) => Changed(name, "leave"), output);

    [Fact, ProvesFamily(FamilyId, Scenario.Replacement, Partition = PlayersDiscard)]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task PlayersDiscard_Replacement() => Proof.Sweep(PlayersDiscard, Variant.Plain, Replaced, output);
}
