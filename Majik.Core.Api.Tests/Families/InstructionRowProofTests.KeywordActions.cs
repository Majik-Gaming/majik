using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class InstructionRowProofTests
{
    private const string KeywordActions = "keyword-action";

    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = KeywordActions)]
    public Task KeywordActions_Baseline() => Baseline(KeywordActions);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = KeywordActions)]
    public Task KeywordActions_ControlChange() => Sweep(KeywordActions, Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = KeywordActions)]
    public Task KeywordActions_Multiplayer() => Sweep(KeywordActions, Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(F, Scenario.Copy, Partition = KeywordActions)]
    public Task KeywordActions_Copy() => Sweep(KeywordActions, Variant.Copy);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = KeywordActions)]
    public Task KeywordActions_Countered() => Countered(KeywordActions);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = KeywordActions)]
    public Task KeywordActions_Replacement() => RestInPeace(KeywordActions);
}
