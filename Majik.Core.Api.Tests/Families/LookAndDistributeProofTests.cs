using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class LookAndDistributeProofTests(ITestOutputHelper output)
{
    private const string Family = InstructionSpellFamily.FamilyName;
    private const string Proof = "line." + Family;
    private const string Row = LookAndDistributeSpellGame.RowId;
    private static BoardSpellGame Game => (BoardSpellGame)SpellRowGame.For(Row);

    [Fact, ProvesFamily(Proof, Scenario.Baseline, Partition = Row)]
    public Task ReadingAndRemovingTheInstruction() =>
        ProofRunner.For(new InstructionSpellProof()).Baseline(new LineReading(Family, $"{Row};{Game.Words}"));

    [Fact, ProvesFamily(Proof, Scenario.ControlChange, Partition = Row)]
    public Task UsesTheCastersLibrary() => Sweep(Variant.ControlChange);

    [Fact, ProvesFamily(Proof, Scenario.ThreeSeats, Partition = Row)]
    public Task AtThreeSeats() => Sweep(Variant.ThreeSeats);

    [Fact, ProvesFamily(Proof, Scenario.Copy, Partition = Row)]
    public Task CopyUsesItsControllersLibrary() => Sweep(Variant.Copy);

    [Fact, ProvesFamily(Proof, Scenario.LastKnownInformation, Partition = Row)]
    public Task CounteredThenCastAgain() =>
        new InstructionSpellProof().Sweep(Row, Variant.Plain, Game.CounteredThenCastAgain, output);

    [Fact, ProvesFamily(Proof, Scenario.Replacement, Partition = Row)]
    public Task RestInPeaceReplacesTheGraveyardPlacement() => new InstructionSpellProof().Sweep(
        Row, Variant.Plain, (name, variant) => Game.Play(name, variant, 4, restInPeace: true), output);

    private Task Sweep(Variant variant) =>
        new InstructionSpellProof().Sweep(Row, variant, (name, scenario) => Game.PlayCard(name, scenario), output);
}
