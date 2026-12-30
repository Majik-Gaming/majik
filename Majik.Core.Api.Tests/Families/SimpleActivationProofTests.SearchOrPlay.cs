using Majik.Core.CardText;
using Majik.Core.Api.Tests.NodePilot;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SimpleActivationProofTests
{
    [Fact, ExpectsRefusedAnswer(typeof(Majik.Core.Decisions.ChooseTargets))]
    public async Task ExileChoiceMutationsFailTheirPrintedGames()
    {
        var family = FamilyRegistry.Audited.Single(candidate => candidate.Id == FamilyId);
        var proof = family.Proof!;
        var readings = proof.Cases.Where(reading => proof.PartitionOf(reading) is
            "exile-top-choose-play" or "named-exile-search").ToArray();
        Assert.NotEmpty(readings);
        Assert.Empty(await FamilyAudit.Survivors(family, readings));
    }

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
