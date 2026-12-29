using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SimpleActivationProofTests
{
    private const string Search = SearchInstructionRow.Name;

    [Fact, ProvesFamily(FamilyId, Scenario.Baseline, Partition = Search)]
    public Task Search_Baseline() => Sweep(Search, Variant.Plain);
    [Fact, ProvesFamily(FamilyId, Scenario.ControlChange, Partition = Search)]
    public Task Search_ControlChange() => Sweep(Search, Variant.ControlChange);
    [Fact, ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = Search)]
    public Task Search_ThreeSeats() => Sweep(Search, Variant.ThreeSeats);
    [Fact, ProvesFamily(FamilyId, Scenario.Copy, Partition = Search)]
    public Task Search_Copy() => Sweep(Search, Variant.Copy);
    [Fact, ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = Search)]
    public Task Search_SourceChanges() => Proof.Sweep(Search, Variant.Plain, (name, _) => Changed(name, "control"), output);
}
