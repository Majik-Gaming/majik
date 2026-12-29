using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SimpleActivationProofTests
{
    private const string UntapSource = UntapSourceRow.Partition;

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = UntapSource)]
    public Task SelfUntapOnThePrintedCard() => Sweep(UntapSource, Variant.Plain);

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = UntapSource)]
    public Task SelfUntapUnderAnotherController() => Sweep(UntapSource, Variant.ControlChange);

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = UntapSource)]
    public Task SelfUntapAtThreeSeats() => Sweep(UntapSource, Variant.ThreeSeats);

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = UntapSource)]
    public Task SelfUntapAsATokenCopy() => Sweep(UntapSource, Variant.Copy);
}
