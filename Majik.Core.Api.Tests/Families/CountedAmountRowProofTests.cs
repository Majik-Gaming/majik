using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The cells of the counted-amount row of <see cref="InstructionSpellFamily"/>, each a real game.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class CountedAmountRowProofTests(ITestOutputHelper output)
{
    private const string F = "line." + InstructionSpellFamily.FamilyName;
    private const string Counted = "counted";

    private static BoardSpellGame Game => (BoardSpellGame)SpellRowGame.For(Counted);

    private Task Sweep(Variant variant) =>
        new InstructionSpellProof().Sweep(Counted, variant, (name, variant) => Game.PlayCard(name, variant), output);

    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = Counted)]
    public Task Baseline() => ProofRunner.For(new InstructionSpellProof()).Baseline(
        new LineReading(InstructionSpellFamily.FamilyName, $"{Counted};{Game.Words}"));
    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = Counted)]
    public Task ControlChange() => Sweep(Variant.ControlChange);
    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = Counted)]
    public Task ThreeSeats() => Sweep(Variant.ThreeSeats);
    [Fact, ProvesFamily(F, Scenario.Copy, Partition = Counted)]
    public Task Copy() => Sweep(Variant.Copy);
    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = Counted)]
    public Task Countered() => new InstructionSpellProof().Sweep(Counted, Variant.Plain, Game.CounteredThenCastAgain, output);
    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = Counted)]
    public Task RestInPeace() => new InstructionSpellProof().Sweep(Counted, Variant.Plain,
        (name, variant) => Game.Play(name, variant, 2, restInPeace: true), output);
}
