using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class InstructionRowProofTests
{
    private const string Search = SearchInstructionRow.Name;

    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = Search)]
    public Task Search_Baseline() => Baseline(Search);
    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = Search)]
    public Task Search_ControlChange() => Sweep(Search, Variant.ControlChange);
    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = Search)]
    public Task Search_ThreeSeats() => Sweep(Search, Variant.ThreeSeats);
    [Fact, ProvesFamily(F, Scenario.Copy, Partition = Search)]
    public Task Search_Copy() => Sweep(Search, Variant.Copy);
    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = Search)]
    public Task Search_Countered() => Countered(Search);
    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = Search)]
    public Task Search_RestInPeace() => RestInPeace(Search);
}
