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
    [InlineData("Whenever a Dragon attacks, create a 6/6 red Dragon creature token with flying.")]
    [InlineData("Whenever a Dragon an opponent controls attacks, create a 6/6 red Dragon creature token with flying.")]
    [InlineData("Whenever another Dragon you control attacks, create a 6/6 red Dragon creature token with flying.")]
    [InlineData("Whenever one or more Dragons you control attack, create a 6/6 red Dragon creature token with flying.")]
    [InlineData("Whenever a Dragon you control attacks, if you control a Mountain, create a 6/6 red Dragon creature token with flying.")]
    [InlineData("Whenever a Dragon you control attacks, you may create a 6/6 red Dragon creature token with flying.")]
    [InlineData("Whenever a Dragon you control attacks, it gains double strike and flying until end of turn.")]
    [InlineData("Whenever a Dragon you control attacks, create two 6/6 red Dragon creature tokens with flying.")]
    [InlineData("Whenever a Dragon you control attacks, create a 6/6 red Dragon creature token with flying and draw a card.")]
    public void UnsupportedConditionsAndEffectsHaveNoWholeLineClaim(string text)
    {
        var row = new CardEntity { Name = "Zz Fixture Dragon", TypeLine = "Creature — Dragon", OracleText = text };

        DefinitionGenerator.Readers.Where(family => family.Read(row, text) is not null).Should().BeEmpty();
        OracleTriggeredAbilityBinder.InstallsFrame(row, text).Should().BeFalse();
    }
}
