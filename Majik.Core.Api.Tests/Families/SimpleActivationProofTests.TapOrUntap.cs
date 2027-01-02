using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SimpleActivationProofTests
{
    private const string TapOrUntap = "tap-or-untap";

    [Fact, Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = TapOrUntap)]
    public Task TapOrUntap_OnThePrintedCard() => Sweep(TapOrUntap, Variant.Plain);
    [Fact, Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = TapOrUntap)]
    public Task TapOrUntap_UnderAnotherController() => Sweep(TapOrUntap, Variant.ControlChange);
    [Fact, Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = TapOrUntap)]
    public Task TapOrUntap_AtThreeSeats() => Sweep(TapOrUntap, Variant.ThreeSeats);
    [Fact, Trait("ReleaseCohortFiltered", "check")]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = TapOrUntap)]
    public Task TapOrUntap_AsATokenCopy() => Sweep(TapOrUntap, Variant.Copy);
}
