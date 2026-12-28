using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class DoubleCountersSpellProofTests(ITestOutputHelper output)
{
    private const string Family = "line." + InstructionSpellFamily.FamilyName;
    private const string Row = "double-counters";
    private static BoardSpellGame Game => (BoardSpellGame)SpellRowGame.For(Row);

    [Fact, ProvesFamily(Family, Scenario.Baseline, Partition = Row)]
    public Task Baseline() => ProofRunner.For(new InstructionSpellProof())
        .Baseline(new LineReading(InstructionSpellFamily.FamilyName, $"{Row};{Game.Words}"));

    [Fact, ProvesFamily(Family, Scenario.ControlChange, Partition = Row)]
    public Task OtherController() => Sweep(Variant.ControlChange);

    [Fact, ProvesFamily(Family, Scenario.ThreeSeats, Partition = Row)]
    public Task ThreeSeats() => Sweep(Variant.ThreeSeats);

    [Fact, ProvesFamily(Family, Scenario.Copy, Partition = Row)]
    public Task Copy() => Sweep(Variant.Copy);

    [Fact, ProvesFamily(Family, Scenario.LastKnownInformation, Partition = Row)]
    public Task Countered() => new InstructionSpellProof().Sweep(Row, Variant.Plain, Game.CounteredThenCastAgain, output);

    [Fact, ProvesFamily(Family, Scenario.Replacement, Partition = Row)]
    public Task Replacement() => new InstructionSpellProof().Sweep(Row, Variant.Plain,
        (name, variant) => Game.Play(name, variant, 2, restInPeace: true), output);

    private Task Sweep(Variant variant) =>
        new InstructionSpellProof().Sweep(Row, variant, (name, v) => Game.PlayCard(name, v), output);
}
