using Majik.Core.CardText;
using Majik.Core.Api.Tests.NodePilot;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SimpleActivationProofTests
{
    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = "exile-top-choose-play")]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = "named-exile-search")]
    public Task ExileChoicesUnderAnotherController() => ExileChoices(Variant.ControlChange);

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = "exile-top-choose-play")]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = "named-exile-search")]
    public Task ExileChoicesAtThreeSeats() => ExileChoices(Variant.ThreeSeats);

    [Fact]
    [Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = "exile-top-choose-play")]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = "named-exile-search")]
    public Task ExileChoicesAsTokenCopies() => ExileChoices(Variant.Copy);

    private async Task ExileChoices(Variant variant)
    {
        await Sweep("exile-top-choose-play", variant);
        await Sweep("named-exile-search", variant);
    }
}
