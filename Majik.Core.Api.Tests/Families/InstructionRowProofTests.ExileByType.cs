using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardText;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class InstructionRowProofTests
{
    private const string ExileByType = "exile-graveyard-by-type";

    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = ExileByType)]
    public Task ExileByType_Baseline() => Baseline(ExileByType);
    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = ExileByType)]
    public Task ExileByType_ControlChange() => Sweep(ExileByType, Variant.ControlChange);
    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = ExileByType)]
    public Task ExileByType_ThreeSeats() => Sweep(ExileByType, Variant.ThreeSeats);
    [Fact, ProvesFamily(F, Scenario.Copy, Partition = ExileByType)]
    public Task ExileByType_Copy() => Sweep(ExileByType, Variant.Copy);
    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = ExileByType)]
    public Task ExileByType_Countered() => Countered(ExileByType);
    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = ExileByType)]
    public Task ExileByType_RestInPeace() => RestInPeace(ExileByType);
}
