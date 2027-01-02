using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class InstructionRowProofTests
{
    private const string Switch = SwitchPowerAndToughnessRow.Partition;

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = Switch)]
    public Task SwitchPowerAndToughness_Baseline() => Baseline(Switch);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = Switch)]
    public Task SwitchPowerAndToughness_ControlChange() => Sweep(Switch, Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = Switch)]
    public Task SwitchPowerAndToughness_ThreeSeats() => Sweep(Switch, Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(F, Scenario.Copy, Partition = Switch)]
    public Task SwitchPowerAndToughness_Copy() => Sweep(Switch, Variant.Copy);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = Switch)]
    public Task SwitchPowerAndToughness_Countered() => Countered(Switch);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = Switch)]
    public Task SwitchPowerAndToughness_RestInPeace() => RestInPeace(Switch);
}
