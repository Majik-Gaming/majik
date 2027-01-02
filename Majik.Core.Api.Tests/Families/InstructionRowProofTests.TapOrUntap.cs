using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class InstructionRowProofTests
{
    private const string TapOrUntap = "tap-or-untap";

    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = TapOrUntap)]
    public Task TapOrUntap_Baseline() => Baseline(TapOrUntap);
    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = TapOrUntap)]
    public Task TapOrUntap_ControlChange() => Sweep(TapOrUntap, Variant.ControlChange);
    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = TapOrUntap)]
    public Task TapOrUntap_ThreeSeats() => Sweep(TapOrUntap, Variant.ThreeSeats);
    [Fact, ProvesFamily(F, Scenario.Copy, Partition = TapOrUntap)]
    public Task TapOrUntap_Copy() => Sweep(TapOrUntap, Variant.Copy);
    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = TapOrUntap)]
    public Task TapOrUntap_Countered() => Countered(TapOrUntap);
    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = TapOrUntap)]
    public Task TapOrUntap_RestInPeace() => RestInPeace(TapOrUntap);
}
