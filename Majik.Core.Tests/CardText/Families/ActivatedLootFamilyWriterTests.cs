using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's reader and writer")]
public sealed class ActivatedLootFamilyWriterTests
{
    private static readonly ActivatedLootFamily Family = new();

    [Theory]
    [InlineData("Erratic Visionary", "{1}{U};1;1", "Mana(\"{1}{U}\").Tap()", 1)]
    [InlineData("Jalum Tome", "{2};1;1", "Mana(\"{2}\").Tap()", 1)]
    [InlineData("Merfolk Looter", ";1;1", "Tap()", 1)]
    [InlineData("Emmessi Tome", "{5};1;2", "Mana(\"{5}\").Tap()", 2)]
    [InlineData("Pilfering Hawk", "{S};1;1", "Mana(\"{S}\").Tap()", 1)]
    public void TheGeneratorWritesTheExactFrame(string name, string parameters, string payment, int draws)
    {
        var row = Pool(name);
        var line = PrintedLines.Of(row).Single(l => Family.Read(row, l.RecordText) is not null);
        var reading = Family.Read(row, line.RecordText)!;
        reading.Parameters.Should().Be(parameters);
        Family.TryRender(reading).Should().Be(line.RecordText);
        Family.Uncite(Family.Cite(reading), row).Should().Be(reading);

        var card = Written(row);
        var ability = Family.Define(reading)!.Value[0];
        card.Definition.Faces[0].Abilities.Should().Contain(ability);
        AbilitySource.PrintedLine(ability, out var labelOnly).Should().Be(line.Text);
        labelOnly.Should().BeFalse();
        DefinitionSource.Write(card).Should().Contain($".Activated(static costs => costs.{payment}, static _ => {{ }}, "
            + $"new EffectDef.Sequence(Seq.Of<EffectDef>(new EffectDef.Draw(new QuantityDef.Fixed({draws})), new EffectDef.Discard(1))))")
            .And.NotContain(line.Text);
    }

    [Fact]
    public void AReadBesideOtherParagraphs_WritesItsOwnActivation()
    {
        var row = Pool("Harrier Strix");
        var line = PrintedLines.Of(row).Single(l => Family.Read(row, l.RecordText) is not null);
        var reading = Family.Read(row, line.RecordText)!;
        reading.Parameters.Should().Be("{2}{U};0;1");
        var writer = (IAbilitySourceWriter)Family;
        writer.TryWriteAbility(Family.Define(reading)!.Value[0], row.Name)!.Value.Call
            .Should().StartWith("Activated(static costs => costs.Mana(\"{2}{U}\"), static _ => { },");
        Refused(Row("Zz Fixture", text: line.Text + "\nZz unread rules line.")).Should().ContainSingle()
            .Which.Should().Be("line 2 is not read whole by any family");
    }

    [Theory]
    [InlineData(": Draw a card, then discard a card.")]
    [InlineData("{X}, {T}: Draw a card, then discard a card.")]
    [InlineData("{Z}: Draw a card, then discard a card.")]
    [InlineData("{T}, {1}: Draw a card, then discard a card.")]
    [InlineData("{T}, {T}: Draw a card, then discard a card.")]
    [InlineData("{1}, Discard a card: Draw a card, then discard a card.")]
    [InlineData("{T}: Draw two cards, then discard three cards.")]
    [InlineData("{T}: Draw a card, then discard a card")]
    [InlineData("{T}: Discard a card, then draw a card.")]
    [InlineData("{T}: Target player draws a card, then discards a card.")]
    [InlineData("{T}: Draw a card, then discard a card. Activate only as a sorcery.")]
    [InlineData("{T}: Draw a card, then you may discard a card.")]
    [InlineData("{T}: You may draw a card. If you do, discard a card.")]
    [InlineData("{T}: Draw a card, then discard a card at random.")]
    [InlineData("{T}: Each player draws a card, then discards a card.")]
    [InlineData("{T}: Draw a card, then discard a card. Create a Treasure token.")]
    [InlineData("{T}: Choose one — Draw a card, then discard a card.")]
    [InlineData("{T}, Sacrifice this creature: Draw a card, then discard a card.")]
    public void NeighboringLinesAreRefused(string line) => Family.Read(Row("Zz Fixture", text: line), line).Should().BeNull();

    [Theory]
    [InlineData(";0;1")]
    [InlineData(";1;01")]
    [InlineData("{T};1;1")]
    [InlineData("{U};true;1")]
    [InlineData("{U};0;3")]
    [InlineData("{U};0;1;")]
    public void NoncanonicalParametersNeitherPrintNorDefine(string parameters)
    {
        var reading = new LineReading("activated-loot", parameters);
        Family.TryRender(reading).Should().BeNull();
        Family.Define(reading).Should().BeNull();
    }

    [Fact]
    public void EveryPartOfTheActualDefinitionMustMatchTheWriter()
    {
        var generated = Written(Pool("Erratic Visionary"));
        var frame = (ActivatedAbilityDef)generated.Definition.Faces[0].Abilities.Single();
        var sequence = (EffectDef.Sequence)frame.Effect;
        var writer = (IAbilitySourceWriter)Family;
        writer.TryWriteAbility(frame, "First").Should().Be(writer.TryWriteAbility(frame, "Second"));
        ActivatedAbilityDef[] mutants =
        [
            frame with { Boast = true }, frame with { MaxSpeed = true }, frame with { ActivatedFrom = ZoneType.Graveyard },
            new(frame.Costs, frame.Targets, frame.Effect, TimingDef.OncePerTurn),
            new(frame.Costs, frame.Targets, frame.Effect, frame.Timing, "Loot"),
            new(frame.Costs, Seq.Of(TargetSpec.Creature()), frame.Effect, frame.Timing),
            new(Seq.Of(frame.Costs.Reverse().ToArray()), frame.Targets, frame.Effect, frame.Timing),
            new(frame.Costs, frame.Targets, sequence.Steps[0], frame.Timing),
            new(frame.Costs, frame.Targets, new EffectDef.Sequence(Seq.Of(sequence.Steps.Reverse().ToArray())), frame.Timing),
            new(frame.Costs, frame.Targets, new EffectDef.Sequence(Seq.Of(sequence.Steps[0], new EffectDef.Discard(2))), frame.Timing),
            new(frame.Costs, frame.Targets, new EffectDef.Sequence(Seq.Of<EffectDef>(
                new EffectDef.Draw(new QuantityDef.X()), new EffectDef.Discard(1))), frame.Timing),
        ];
        foreach (var mutant in mutants)
        {
            writer.TryWriteAbility(mutant, generated.Card).Should().BeNull();
            writer.TryPrintAbility(mutant).Should().BeNull();
        }

        var changed = WithAbilities(generated, new ActivatedAbilityDef(frame.Costs, default,
            new EffectDef.Sequence(Seq.Of<EffectDef>(new EffectDef.Draw(new QuantityDef.Fixed(2)), new EffectDef.Discard(1))), frame.Timing));
        DefinitionSource.Write(changed).Should().Contain("new QuantityDef.Fixed(2)").And.NotBe(DefinitionSource.Write(generated));

        var manaOnly = Family.Define(new LineReading("activated-loot", "{2}{U};0;1"))!.Value.Single();
        var changedPayment = WithAbilities(generated, manaOnly);
        DefinitionSource.Write(changedPayment).Should().Contain("costs.Mana(\"{2}{U}\"), static _ => { }")
            .And.NotBe(DefinitionSource.Write(generated));
    }

    [Fact]
    public void TheSectionAndTheActualFaceMatter()
    {
        var leveler = Pool("Enclave Cryptologist");
        var level = PrintedLines.Of(leveler).Single(l => l.Text == "{T}: Draw a card, then discard a card.");
        Family.Read(leveler, level.RecordText).Should().BeNull();
        Family.Read(Row("Zz Fixture Instant", "Instant", level.Text), level.Text).Should().BeNull();

        var row = Pool("Soulcipher Board // Cipherbound Spirit");
        var back = PrintedLines.Of(row).Single(l => l.Face == "Cipherbound Spirit" && l.Text.Contains("discard a card.", StringComparison.Ordinal));
        var reading = Family.Read(row, back.RecordText)!;
        reading.Rest.Should().Be(back.Face);
        Family.Uncite(Family.Cite(reading), row).Should().Be(reading);
        Family.TryRender(reading).Should().Be(back.RecordText);
        Family.Read(row, back.Text).Should().BeNull();
        Family.Read(row, "Soulcipher Board: " + back.Text).Should().BeNull();
    }

    [Fact]
    public void AFaceCitationMustSelectOnePermanentFace()
    {
        const string line = "{T}: Draw a card, then discard a card.";
        var card = Row("Front // Back", "Artifact // Creature", layout: "transform");
        card.Faces = [new("Front", TypeLine: "Artifact", OracleText: line), new("Back", TypeLine: "Creature", OracleText: line)];
        var front = Family.Read(card, $"Front: {line}")!;
        Family.Read(card, $"Back: {line}")!.Rest.Should().Be("Back");
        Family.Uncite(Family.Cite(front), card).Should().BeNull();

        card.Faces = [card.Faces[0], card.Faces[1] with { TypeLine = "Instant" }];
        Family.Read(card, $"Back: {line}").Should().BeNull();
        Family.Uncite(Family.Cite(front), card).Should().Be(front);
    }
}
