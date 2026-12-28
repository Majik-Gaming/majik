using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class PhaseOutSpellProofTests
{
    private const string Family = "line." + InstructionSpellFamily.FamilyName;
    private const string Partition = PhaseOutSpellGame.Partition;
    private const string Ripple = "Reality Ripple";

    [Fact, ProvesFamily(Family, Scenario.Baseline, Partition = Partition)]
    public async Task TheReadingPhasesItsChosenObjects()
    {
        var proof = ProofRunner.For(new InstructionSpellProof());
        foreach (var words in new[] { PhaseOutSpellGame.Example, PhaseOutSpellGame.AfterCounters })
            await proof.Baseline(new LineReading(InstructionSpellFamily.FamilyName, $"{Partition};{words}"));
    }

    [Fact, ProvesFamily(Family, Scenario.ControlChange, Partition = Partition)]
    public Task TheSpellPhasesThePermanentUnderItsCurrentController() => Play(Variant.ControlChange);

    [Fact, ProvesFamily(Family, Scenario.ThreeSeats, Partition = Partition)]
    public Task TheSpellCanChooseAcrossTheTable() => Play(Variant.ThreeSeats, 3);

    [Fact, ProvesFamily(Family, Scenario.Copy, Partition = Partition)]
    public Task TheCopiedSpellPhasesTheSharedTargetBeforeTheOriginal() => Play(Variant.Copy, 4);

    [Fact, ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Partition)]
    public Task ACounteredSpellDoesNotPhaseItsTarget() =>
        new PhaseOutSpellGame().CounteredThenCastAgain(Ripple, Variant.Plain);

    private static Task Play(Variant variant, int seats = 2) =>
        new PhaseOutSpellGame().PlayCard(Ripple, variant, seats);
}
