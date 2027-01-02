using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SimpleActivationProofTests
{
    private const string Switch = SwitchPowerAndToughnessRow.Partition;

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.Baseline, Partition = Switch)]
    public Task SwitchesPowerAndToughness() => Sweep(Switch, Variant.Plain);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Switch)]
    public Task SwitchesUnderAnotherController() => Sweep(Switch, Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Switch)]
    public Task SwitchesAtThreeSeats() => Sweep(Switch, Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.Copy, Partition = Switch)]
    public Task SwitchesAsACopy() => Sweep(Switch, Variant.Copy);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Switch)]
    public Task SwitchUsesTheOriginalObjectAfterTheSourceLeaves() =>
        Proof.Sweep(Switch, Variant.Plain, (name, _) => Changed(name, "return"), output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.Replacement, Partition = Switch)]
    public Task SwitchesWithAGraveyardReplacementInPlay() => Proof.Sweep(Switch, Variant.Plain, Replaced, output);
}
