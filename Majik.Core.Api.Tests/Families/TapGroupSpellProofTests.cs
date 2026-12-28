using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class TapGroupSpellProofTests(ITestOutputHelper output)
{
    private const string F = "line." + InstructionSpellFamily.FamilyName;
    private const string Row = TapGroupSpellGame.Partition;
    private static BoardSpellGame Game => (BoardSpellGame)SpellRowGame.For(Row);

    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = Row)]
    public Task Baseline() => ProofRunner.For(new InstructionSpellProof()).Baseline(new LineReading(InstructionSpellFamily.FamilyName, $"{Row};{Game.Words}"));

    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = Row)]
    public Task OtherController() => Sweep(Variant.ControlChange);
    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = Row)]
    public Task ThreeSeats() => Sweep(Variant.ThreeSeats);
    [Fact, ProvesFamily(F, Scenario.Copy, Partition = Row)]
    public Task Copy() => Sweep(Variant.Copy);
    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = Row)]
    public Task Countered() => new InstructionSpellProof().Sweep(Row, Variant.Plain, Game.CounteredThenCastAgain, output);
    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = Row)]
    public Task Replacement() => new InstructionSpellProof().Sweep(Row, Variant.Plain,
        (name, variant) => Game.Play(name, variant, 2, restInPeace: true), output);

    private Task Sweep(Variant variant) => new InstructionSpellProof().Sweep(Row, variant, (name, v) => Game.PlayCard(name, v), output);
}
