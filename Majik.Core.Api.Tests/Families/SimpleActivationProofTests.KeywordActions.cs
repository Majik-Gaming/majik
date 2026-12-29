using Majik.Core.CardText.Families;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SimpleActivationProofTests
{
    private const string KeywordActions = "keyword-action";

    [Fact, ProvesFamily(FamilyId, Scenario.Baseline, Partition = KeywordActions)]
    public Task KeywordActions_Baseline() =>
        ProofRunner.For(Proof).Baseline(new LineReading(SimpleActivationFamily.FamilyName,
            $"{KeywordActions};{{3}}: This creature connives."));

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.ControlChange, Partition = KeywordActions)]
    public Task KeywordActions_ControlChange() => Sweep(KeywordActions, Variant.ControlChange);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = KeywordActions)]
    public Task KeywordActions_Multiplayer() => Sweep(KeywordActions, Variant.ThreeSeats);

    [Trait("ReleaseCohortFiltered", "check")]
    [Fact, ProvesFamily(FamilyId, Scenario.Copy, Partition = KeywordActions)]
    public Task KeywordActions_Copy() => Sweep(KeywordActions, Variant.Copy);
}
