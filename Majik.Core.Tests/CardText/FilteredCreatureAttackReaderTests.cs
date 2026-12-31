using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Xunit;

namespace Majik.Core.Tests.CardText;

[Trait("Category", "Guard")]
public sealed class FilteredCreatureAttackReaderTests
{
    internal const string Printed =
        "Whenever a Dragon you control attacks, create a 6/6 red Dragon creature token with flying.";

    [Fact]
    public void TheCompletePrintedAttackTriggerReadsAndWrites()
    {
        var row = EmbeddedCardRepository.Shared.GetByName("Utvara Hellkite")!;
        var family = new TriggeredLineFamily();

        var reading = family.Read(row, Printed);

        reading.Should().NotBeNull();
        family.TryRender(reading!).Should().Be(Printed);
        family.Uncite(family.Cite(reading!), row).Should().Be(reading);
        var frame = family.Define(reading!)!.Value.Single().Should().BeOfType<TriggeredAbilityDef>().Subject;
        frame.When.Should().Be(new TriggerDef.ObjectAttacks(ObjectFilter.Is(CardSubtype.Dragon)));
        var effect = frame.Effect.Should().BeOfType<EffectDef.CreateCreatureTokens>().Subject;
        effect.Count.Should().Be(new QuantityDef.Fixed(1));
        effect.Power.Should().Be(6);
        effect.Toughness.Should().Be(6);
        effect.Colors.Should().Equal(ManaColor.Red);
        effect.Subtypes.Should().ContainSingle().Which.Should().Be(CardSubtype.Dragon);
        effect.Keywords.Should().ContainSingle().Which.Should().Be("Flying");
        frame.Targets.Should().BeEmpty();
        frame.If.Should().BeNull();
        frame.Optional.Should().BeFalse();
        OracleTriggeredAbilityBinder.InstallsFrame(row, Printed).Should().BeTrue();
    }

    [Theory]
    [InlineData("Station\n8+ | Flying\n{0}")]
    [InlineData("Choose one —\n• Draw a card.\n• {0}")]
    [InlineData("I, II — Draw a card.\nIII — {0}")]
    [InlineData("Equipped creature has “Flying\n{0}”")]
    [InlineData("Equipped creature has \"Flying\n{0}\"")]
    [InlineData("{0}\nEquipped creature has “Flying\n{0}\nVigilance.”")]
    [InlineData("Equipped creature has \"Flying\n{0}\nVigilance.\"\n{0}")]
    [InlineData("Flying")]
    public void ADetachedParagraphCannotSupplyABindingOrProof(string source)
    {
        var printedRow = EmbeddedCardRepository.Shared.GetByName("Utvara Hellkite")!;
        var row = new CardEntity { Name = printedRow.Name, TypeLine = printedRow.TypeLine, OracleText = string.Format(source, Printed) };
        var family = new TriggeredLineFamily();
        var citation = family.Cite(family.Read(printedRow, Printed)!);

        family.Read(row, Printed).Should().BeNull();
        family.Uncite(citation, row).Should().BeNull();
        OracleTriggeredAbilityBinder.InstallsFrame(row, Printed).Should().BeFalse();
    }

    [Theory]
    [InlineData("a Dragon", TriggerPlayer.APlayer, false)]
    [InlineData("a Dragon an opponent controls", TriggerPlayer.AnOpponent, false)]
    [InlineData("another Dragon you control", TriggerPlayer.You, true)]
    public void TheSharedAttackRowReadsTheNamedDragon(string noun, TriggerPlayer whose, bool another)
    {
        var line = $"Whenever {noun} attacks, create a 6/6 red Dragon creature token with flying.";
        var card = new CardEntity { Name = "Fixture Dragon", TypeLine = "Creature — Dragon", OracleText = line };
        var family = new TriggeredLineFamily();
        var reading = family.Read(card, line).Should().BeOfType<LineReading>().Which;
        var frame = family.Define(reading)!.Value.Single().Should().BeOfType<TriggeredAbilityDef>().Subject;

        frame.When.Should().Be(new TriggerDef.ObjectAttacks(ObjectFilter.Is(CardSubtype.Dragon), whose) { Another = another });
        frame.Effect.Should().BeOfType<EffectDef.CreateCreatureTokens>().Subject.Subtypes.Should().Equal(CardSubtype.Dragon);
        family.TryRender(reading).Should().Be(line);
        OracleTriggeredAbilityBinder.InstallsFrame(card, line).Should().BeTrue();
    }

    [Theory]
    [InlineData("if you control a Mountain, create a 6/6 red Dragon creature token with flying")]
    [InlineData("it gains double strike and flying until end of turn")]
    [InlineData("create two 6/6 red Dragon creature tokens with flying")]
    [InlineData("create a 6/6 red Dragon creature token with flying and draw a card")]
    public void TheSharedRowsCanReadSupportedInstructionsAfterADragonAttacks(string instruction)
    {
        var text = $"Whenever a Dragon you control attacks, {instruction}.";
        var card = new CardEntity { Name = "Fixture Dragon", TypeLine = "Creature — Dragon", OracleText = text };
        var family = new TriggeredLineFamily();
        var reading = family.Read(card, text).Should().BeOfType<LineReading>().Which;
        var frame = family.Define(reading)!.Value.Single().Should().BeOfType<TriggeredAbilityDef>().Subject;

        frame.When.Should().Be(new TriggerDef.ObjectAttacks(ObjectFilter.Is(CardSubtype.Dragon)));
        family.TryRender(reading).Should().Be(text);
        OracleTriggeredAbilityBinder.InstallsFrame(card, text).Should().BeTrue();
    }

    [Theory]
    [InlineData("if you won the last game, create a 6/6 red Dragon creature token with flying")]
    [InlineData("it gains an extra turn until end of turn")]
    [InlineData("you may create a 6/6 red Dragon creature token with flying")]
    public void UnsupportedConditionsAndEffectsHaveNoWholeLineClaim(string instruction)
    {
        var text = $"Whenever a Dragon you control attacks, {instruction}.";
        var row = new CardEntity { Name = "Fixture Dragon", TypeLine = "Creature — Dragon", OracleText = text };

        DefinitionGenerator.Readers.Where(family => family.Read(row, text) is not null).Should().BeEmpty();
        OracleTriggeredAbilityBinder.InstallsFrame(row, text).Should().BeFalse();
    }
}
