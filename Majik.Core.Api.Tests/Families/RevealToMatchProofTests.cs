using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class RevealToMatchProofTests(ITestOutputHelper output)
{
    private const string Family = InstructionSpellFamily.FamilyName;
    private const string Proof = "line." + Family;
    private const string Row = RevealToMatchSpellGame.RowId;
    private static BoardSpellGame Game => (BoardSpellGame)SpellRowGame.For(Row);

    [Fact, ProvesFamily(Proof, Scenario.Baseline, Partition = Row)]
    public async Task EachReadingRevealsOnlyThePrefix()
    {
        foreach (var words in new[] { RevealToMatchSpellGame.HuntWords, RevealToMatchSpellGame.HarvestWords })
            await ProofRunner.For(new InstructionSpellProof()).Baseline(new LineReading(Family, $"{Row};{words}"));
    }

    [Fact, ProvesFamily(Proof, Scenario.ControlChange, Partition = Row)]
    public Task UsesTheCastersLibrary() => Sweep(Variant.ControlChange);

    [Fact, ProvesFamily(Proof, Scenario.ThreeSeats, Partition = Row)]
    public Task AtThreeSeats() => Sweep(Variant.ThreeSeats);

    [Fact, ProvesFamily(Proof, Scenario.Copy, Partition = Row)]
    public Task CopyUsesItsControllersLibrary() => Sweep(Variant.Copy);

    [Fact, ProvesFamily(Proof, Scenario.LastKnownInformation, Partition = Row)]
    public Task CounteredThenCastAgain() =>
        new InstructionSpellProof().Sweep(Row, Variant.Plain, Game.CounteredThenCastAgain, output);

    private Task Sweep(Variant variant) =>
        new InstructionSpellProof().Sweep(Row, variant, (name, scenario) => Game.Play(name, scenario, seats: 2), output);
}
