using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SimpleActivationProofTests
{
    private const string GainControl = GainControlRow.Partition;

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = GainControl)]
    public Task GainControlOnThePrintedCard() => Sweep(GainControl, Variant.Plain);

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = GainControl)]
    public Task GainControlUnderAnotherController() => Sweep(GainControl, Variant.ControlChange);

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = GainControl)]
    public Task GainControlAtThreeSeats() => Sweep(GainControl, Variant.ThreeSeats);

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = GainControl)]
    public Task GainControlAsATokenCopy() => Sweep(GainControl, Variant.Copy);
}
