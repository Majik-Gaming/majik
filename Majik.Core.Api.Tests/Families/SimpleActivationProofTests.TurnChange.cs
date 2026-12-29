using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SimpleActivationProofTests
{
    private const string TurnChange = TurnChangeActivationRow.Partition;
    private const string RestrictCombat = "restrict-combat";

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory, InlineData(TurnChange), InlineData(RestrictCombat)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = TurnChange)]
    [ProvesFamily(FamilyId, Scenario.Baseline, Partition = RestrictCombat)]
    public Task TurnChangeAsPrinted(string row) => Sweep(row, Variant.Plain);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory, InlineData(TurnChange), InlineData(RestrictCombat)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = TurnChange)]
    [ProvesFamily(FamilyId, Scenario.ControlChange, Partition = RestrictCombat)]
    public Task TurnChangeUnderAnotherController(string row) => Sweep(row, Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory, InlineData(TurnChange), InlineData(RestrictCombat)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = TurnChange)]
    [ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = RestrictCombat)]
    public Task TurnChangeAtThreeSeats(string row) => Sweep(row, Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Theory, InlineData(TurnChange), InlineData(RestrictCombat)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = TurnChange)]
    [ProvesFamily(FamilyId, Scenario.Copy, Partition = RestrictCombat)]
    public Task TurnChangeAsATokenCopy(string row) => Sweep(row, Variant.Copy);
}
