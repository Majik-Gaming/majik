using Majik.Core.CardText;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText.Families;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SimpleActivationProofTests
{
    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.ControlChange, Partition = SimpleInstructionRows.PhaseOut)]
    public Task AnActivationPhasesTheSelectedPermanentUnderAnotherController() =>
        Sweep(SimpleInstructionRows.PhaseOut, Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = SimpleInstructionRows.PhaseOut)]
    public Task PhaseOutActivationsAtThreeSeats() => Sweep(SimpleInstructionRows.PhaseOut, Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.Copy, Partition = SimpleInstructionRows.PhaseOut)]
    public Task CopiesHaveTheirOwnPhaseOutActivations() => Sweep(SimpleInstructionRows.PhaseOut, Variant.Copy);
}
