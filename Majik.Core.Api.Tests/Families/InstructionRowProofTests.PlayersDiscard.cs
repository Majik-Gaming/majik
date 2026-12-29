using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class InstructionRowProofTests
{
    private const string PlayersDiscard = "players-discard";

    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = PlayersDiscard)]
    public Task PlayersDiscard_Baseline() => Baseline(PlayersDiscard);

    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = PlayersDiscard)]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task PlayersDiscard_ControlChange() => Sweep(PlayersDiscard, Variant.ControlChange);

    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = PlayersDiscard)]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task PlayersDiscard_Multiplayer() => Sweep(PlayersDiscard, Variant.ThreeSeats);

    [Fact, ProvesFamily(F, Scenario.Copy, Partition = PlayersDiscard)]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task PlayersDiscard_Copy() => Sweep(PlayersDiscard, Variant.Copy);

    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = PlayersDiscard)]
    public Task PlayersDiscard_Countered() => Countered(PlayersDiscard);

    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = PlayersDiscard)]
    public Task PlayersDiscard_RestInPeace() => RestInPeace(PlayersDiscard);
}
