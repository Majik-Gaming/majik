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

    // Numbers outside the pool use the same board, even in a fixture with no card to look up.
    [Theory]
    [InlineData("Sample deals 2 damage to each creature without flying and each player. If this spell was kicked, it deals 3 damage to each creature without flying and each player instead", "Sample")]
    [InlineData("target creature gets +2/+1 until end of turn. If this spell was kicked, that creature gets +6/+3 until end of turn instead", null)]
    [InlineData("create a token that's a copy of target creature. If this spell was kicked, create three of those tokens instead", null)]
    [InlineData("create two 2/2 white Knight creature tokens with vigilance. If this spell was kicked, create three of those tokens instead", null)]
    [InlineData("prevent all combat damage target creature would deal this turn. If this spell was kicked, prevent all combat damage another target creature would deal this turn", null)]
    public async Task AShortenedInstructionNeedsItsLine(string words, string? self)
    {
        var reading = new LineReading(InstructionSpellFamily.FamilyName, $"{Kicked};{words}", Self: self);
        var runner = ProofRunner.For(new InstructionSpellProof());
        await runner.Baseline(reading);
        Assert.True(await runner.KillsLineRemoval(reading));
    }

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
