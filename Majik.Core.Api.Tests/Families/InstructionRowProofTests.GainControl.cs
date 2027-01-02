using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class InstructionRowProofTests
{
    private const string GainControl = GainControlSpellGame.Partition;

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = GainControl)]
    public Task GainControl_Baseline() => Baseline(GainControl);
    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = GainControl)]
    public Task GainControl_ControlChange() => Sweep(GainControl, Variant.ControlChange);
    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = GainControl)]
    public Task GainControl_ThreeSeats() => Sweep(GainControl, Variant.ThreeSeats);
    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(F, Scenario.Copy, Partition = GainControl)]
    public Task GainControl_Copy() => Sweep(GainControl, Variant.Copy);
    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = GainControl)]
    public Task GainControl_Countered() => Countered(GainControl);
    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = GainControl)]
    public Task GainControl_RestInPeace() => RestInPeace(GainControl);
}
