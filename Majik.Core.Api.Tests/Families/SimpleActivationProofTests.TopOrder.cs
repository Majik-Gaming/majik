using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SimpleActivationProofTests
{
    private const string TopOrder = "reorder-library-top";

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.Baseline, Partition = TopOrder)]
    public Task OrdersThePrintedLibrary() => Sweep(TopOrder, Variant.Plain);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.ControlChange, Partition = TopOrder)]
    public Task TheNewControllerLooks() => Sweep(TopOrder, Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = TopOrder)]
    public Task OrdersAtThreeSeats() => Sweep(TopOrder, Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.Copy, Partition = TopOrder)]
    public Task TheCopiedSourceCanLook() => Sweep(TopOrder, Variant.Copy);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = TopOrder)]
    public Task OrderingSurvivesTheSourceLeaving() => Proof.Sweep(TopOrder, Variant.Plain, (name, _) => Changed(name, "leave"), output);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.Replacement, Partition = TopOrder)]
    public Task OrdersWithAReplacementInPlay() => Proof.Sweep(TopOrder, Variant.Plain, Replaced, output);
}
