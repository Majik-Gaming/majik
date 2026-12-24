using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The cells of the <c>kicked</c> row (<see cref="KickedSpellGame"/>), each a real game.</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed class KickedSpellProofTests(ITestOutputHelper output)
{
    private const string F = "line." + InstructionSpellFamily.FamilyName;
    private const string Kicked = "kicked";

    private static KickedSpellGame Game => (KickedSpellGame)SpellRowGame.For(Kicked);

    private Task Sweep(Variant variant) => new InstructionSpellProof().Sweep(Kicked, variant, (name, v) => Game.PlayCard(name, v), output);

    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = Kicked)]
    public Task Baseline() => ProofRunner.For(new InstructionSpellProof()).Baseline(
        new LineReading(InstructionSpellFamily.FamilyName, $"{Kicked};{KickedSpellGame.ProofWords}"));

    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = Kicked)]
    public Task ControlChange() => Sweep(Variant.ControlChange);

    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = Kicked)]
    public Task ThreeSeats() => Sweep(Variant.ThreeSeats);

    [Fact, ProvesFamily(F, Scenario.Copy, Partition = Kicked)]
    public Task Copy() => Sweep(Variant.Copy);

    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = Kicked)]
    public Task Countered() => new InstructionSpellProof().Sweep(Kicked, Variant.Plain,
        (name, _) => Game.CounteredThenCastAgain(name), output);

    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = Kicked)]
    public Task RestInPeace() => new InstructionSpellProof().Sweep(Kicked, Variant.Plain,
        (name, v) => Game.Play(name, v, 2, restInPeace: true), output);
}
