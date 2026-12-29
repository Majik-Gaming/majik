using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class InstructionRowProofTests
{
    private const string PutIntoLibrary = PutIntoLibraryRow.Partition;

    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = PutIntoLibrary)]
    public Task PutIntoLibrary_Baseline() => Baseline(PutIntoLibrary);

    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = PutIntoLibrary)]
    public Task PutIntoLibrary_ControlChange() => Sweep(PutIntoLibrary, Variant.ControlChange);

    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = PutIntoLibrary)]
    public Task PutIntoLibrary_ThreeSeats() => Sweep(PutIntoLibrary, Variant.ThreeSeats);

    [Fact, ProvesFamily(F, Scenario.Copy, Partition = PutIntoLibrary)]
    public Task PutIntoLibrary_Copy() => Sweep(PutIntoLibrary, Variant.Copy);

    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = PutIntoLibrary)]
    public Task PutIntoLibrary_Countered() => Countered(PutIntoLibrary);

    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = PutIntoLibrary)]
    public Task PutIntoLibrary_RestInPeace() => RestInPeace(PutIntoLibrary);
}
