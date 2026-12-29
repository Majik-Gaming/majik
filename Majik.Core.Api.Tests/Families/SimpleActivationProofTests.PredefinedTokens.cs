using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SimpleActivationProofTests
{
    private const string PredefinedTokens = "predefined-tokens";

    [Fact, ProvesFamily(FamilyId, Scenario.Baseline, Partition = PredefinedTokens)]
    public Task PredefinedTokens_Baseline() =>
        ProofRunner.For(Proof).Baseline(new LineReading(SimpleActivationFamily.FamilyName,
            PredefinedTokens + ";{1}, {T}: Create two tapped Treasure tokens."));

    [Fact, ProvesFamily(FamilyId, Scenario.ControlChange, Partition = PredefinedTokens)]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task PredefinedTokens_ControlChange() => Sweep(PredefinedTokens, Variant.ControlChange);

    [Fact, ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = PredefinedTokens)]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task PredefinedTokens_Multiplayer() => Sweep(PredefinedTokens, Variant.ThreeSeats);

    [Fact, ProvesFamily(FamilyId, Scenario.Copy, Partition = PredefinedTokens)]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task PredefinedTokens_Copy() => Sweep(PredefinedTokens, Variant.Copy);

    [Fact, ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = PredefinedTokens)]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task PredefinedTokens_SourceLeaves() => Proof.Sweep(PredefinedTokens, Variant.Plain, (name, _) => Changed(name, "leave"), output);
}
