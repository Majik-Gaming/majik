using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class CastManaDrawProofTests(ITestOutputHelper output)
{
    private const string Family = "line." + InstructionSpellFamily.FamilyName;
    private const string Row = CastManaDrawSpellGame.Partition;

    [Fact, ProvesFamily(Family, Scenario.Baseline, Partition = Row)]
    public Task Baseline_DrawsAndLosesLifeForThePaidColors() =>
        ProofRunner.For(new InstructionSpellProof()).Baseline(
            new LineReading(InstructionSpellFamily.FamilyName, $"{Row};{CastManaDrawSpellGame.Words}"));

    [Fact, ProvesFamily(Family, Scenario.ControlChange, Partition = Row)]
    public Task ControlChange_UsesTheCasterAndTheirPayment() => Play(Variant.ControlChange);

    [Fact, ProvesFamily(Family, Scenario.ThreeSeats, Partition = Row)]
    public Task ThreeSeats_OnlyTheCasterDraws() => Play(Variant.ThreeSeats);

    [Fact, ProvesFamily(Family, Scenario.Copy, Partition = Row)]
    public Task Copy_HasNoPayment() => Play(Variant.Copy);

    [Fact, ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Row)]
    public Task LastKnownInformation_ARecastHasItsOwnPayment() => Play(Variant.SourceLeaves);

    [Fact, ProvesFamily(Family, Scenario.Replacement, Partition = Row)]
    public Task Replacement_DoesNotUndoTheDrawOrTheDiscard() => Play(Variant.Replaced);

    private Task Play(Variant variant) => new InstructionSpellProof().Sweep(
        Row, variant, (name, scenario) => new CastManaDrawSpellGame().PlayCard(name, scenario), output);
}
