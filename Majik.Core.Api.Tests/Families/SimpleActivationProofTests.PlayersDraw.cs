using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class SimpleActivationProofTests
{
    private const string PlayersDraw = "players-draw";

    [Fact, ProvesFamily(FamilyId, Scenario.Baseline, Partition = PlayersDraw)]
    public Task PlayersDraw_Baseline() =>
        ProofRunner.For(Proof).Baseline(new LineReading(SimpleActivationFamily.FamilyName,
            PlayersDraw + ";{2}, {T}: Each player draws a card."));

    [Fact, ProvesFamily(FamilyId, Scenario.ControlChange, Partition = PlayersDraw)]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task PlayersDraw_ControlChange() => Sweep(PlayersDraw, Variant.ControlChange);

    [Fact, ProvesFamily(FamilyId, Scenario.ThreeSeats, Partition = PlayersDraw)]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task PlayersDraw_Multiplayer() => Sweep(PlayersDraw, Variant.ThreeSeats);

    [Fact, ProvesFamily(FamilyId, Scenario.Copy, Partition = PlayersDraw)]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task PlayersDraw_Copy() => Sweep(PlayersDraw, Variant.Copy);

    [Fact, ProvesFamily(FamilyId, Scenario.Replacement, Partition = PlayersDraw)]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task PlayersDraw_Replacement() => Proof.Sweep(PlayersDraw, Variant.Plain, Replaced, output);

    [Fact, ProvesFamily(FamilyId, Scenario.LastKnownInformation, Partition = PlayersDraw)]
    [Trait("ReleaseCohortFiltered", "check")]
    public Task PlayersDraw_SourceLeaves() => Proof.Sweep(PlayersDraw, Variant.Plain, (name, _) => Changed(name, "leave"), output);
}
