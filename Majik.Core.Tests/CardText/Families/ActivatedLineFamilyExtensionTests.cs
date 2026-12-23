using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>What the next families put on <see cref="ActivatedLineFamily"/> without changing it: a target (CR 601.2c), two
/// instructions (CR 608.2c), and an instruction that names its own card (CR 201.5). Each family here is the instruction only.</summary>
[Trait("Category", "Guard")]
public sealed class ActivatedLineFamilyExtensionTests
{
    // One effect record, read by the grammar or by the ordered steps.
    private sealed class Of<TEffect>(Func<Phrase, IGrammar, EffectDef?> read) : ActivatedLineFamily("extension-fixture", "CR 602.2")
        where TEffect : EffectDef
    {
        private protected override bool Candidate(string line) => line.Contains(": ", StringComparison.Ordinal);

        private protected override EffectDef? ReadInstruction(Phrase phrase, IGrammar grammar) =>
            read(phrase with { Text = SliceInfo.Lower(phrase.Text) }, grammar);

        private protected override bool Accepts(ActivatedAbilityDef frame) => frame.Effect is TEffect;

        private protected override string PartitionOfFrame(ActivatedAbilityDef frame) => "one";
    }

    private static EffectDef? One(Phrase phrase, IGrammar grammar) => grammar.Read<EffectDef>(NodeKind.Effect, phrase);

    private static readonly ActivatedLineFamily Destroy = new Of<EffectDef.Destroy>(One);
    private static readonly ActivatedLineFamily Counters = new Of<EffectDef.PutCounters>(One);
    private static readonly ActivatedLineFamily Steps = new Of<EffectDef.Instructions>(OrderedSteps.Read);

    [Theory]
    [InlineData("{2}, {T}, Sacrifice a creature: Destroy target artifact.")]
    [InlineData("{1}{B}, Sacrifice this creature: Destroy target creature an opponent controls. Activate only as a sorcery.")]
    public void ATargetIsDeclaredCitedAndWritten(string line)
    {
        var (frame, source) = RoundTrip(Destroy, line);

        frame.Targets.Should().ContainSingle();
        source.Call.Should().Contain("Seq.Of(" + TargetSpecSource.TryWrite(frame.Targets[0]));
        source.Namespaces.Should().Contain(["Majik.Core.CardText.Families", "Majik.Core.Targeting"]);
    }

    [Theory]
    [InlineData("{1}, Sacrifice a creature: You draw two cards and lose 2 life.", 0)]
    [InlineData("{T}, Sacrifice this creature: Draw a card. You gain 1 life.", 0)]
    [InlineData("{T}: Target player loses 1 life and you gain 1 life. Activate only once each turn.", 1)]
    public void TwoInstructionsAreOneFrame(string line, int targets)
    {
        var (frame, source) = RoundTrip(Steps, line);

        frame.Effect.Should().BeOfType<EffectDef.Instructions>().Which.Steps.Count.Should().Be(2);
        frame.Targets.Count.Should().Be(targets);
        source.Call.Should().Contain("new EffectDef.Instructions(");
    }

    [Theory]
    [InlineData("{1}, {T}: Put a +1/+1 counter on this creature.", null)]
    [InlineData("{1}, {T}: Put a +1/+1 counter on Frame Fixture.", "Frame Fixture")]
    public void AnInstructionMayNameItsOwnCard(string line, string? name)
    {
        RoundTrip(Counters, line);
        Counters.Read(Row(line), line)!.Self.Should().Be(name);
    }

    [Theory]
    [InlineData("{T}, Sacrifice a creature: Put a +1/+1 counter on it.")]
    [InlineData("{T}: Put a +1/+1 counter on Another Fixture.")]
    public void AnInstructionThatNamesSomethingElseIsNotRead(string line) =>
        Counters.Read(Row(line), line).Should().BeNull();

    private static (ActivatedAbilityDef Frame, AbilitySourceCall Source) RoundTrip(ActivatedLineFamily family, string line)
    {
        var row = Row(line);
        var reading = family.Read(row, line).Should().BeOfType<LineReading>().Which;
        family.TryRender(reading).Should().Be(line);
        family.Uncite(family.Cite(reading), row).Should().Be(reading);
        var frame = family.Define(reading)!.Value.Should().ContainSingle().Which.Should().BeOfType<ActivatedAbilityDef>().Which;
        ((IAbilitySourceWriter)family).TryPrintAbility(frame).Should().Be(line);
        return (frame, ((IAbilitySourceWriter)family).TryWriteAbility(frame, row.Name)!.Value);
    }

    private static CardEntity Row(string text) => WriterTestKit.Row("Frame Fixture", "Creature — Cleric", text);
}
