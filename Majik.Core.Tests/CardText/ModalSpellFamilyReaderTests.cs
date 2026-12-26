using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Tests.CardText;

/// <summary>The reading of a modal spell line: the frame reads the header and each mode as a whole one-line spell.</summary>
[Trait("Category", "Guard")]
public sealed class ModalSpellFamilyReaderTests
{
    private static (LineReading? Reading, PrintedLine Line, CardEntity Card) Read(string name)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var line = PrintedLines.Of(card).Single(l => l.Number > 0 && l.IsModal);
        var family = DefinitionGenerator.Readers.SingleOrDefault(f => f.Name == "modal-spell");
        return (family?.Read(card, line), line, card);
    }

    [Theory]
    [InlineData("Abrade")]
    public void AChooseOneLineOfModesReadAloneIsReadAndPrintsBack(string name)
    {
        var (reading, line, card) = Read(name);

        reading.Should().NotBeNull();
        var family = DefinitionGenerator.Readers.Single(f => f.Name == "modal-spell");
        LineText.Prints(family.TryRender(reading!)!, line.Text, card).Should().BeTrue();
        family.DefineSpell(reading!).Should().NotBeNull();
        family.Uncite(family.Cite(reading!), card).Should().Be(reading);
    }

    [Fact]
    public void AustereCommandReadsAsExactlyTwoOfFour()
    {
        var (reading, _, _) = Read("Austere Command");

        reading.Should().NotBeNull();
        var family = DefinitionGenerator.Readers.Single(f => f.Name == "modal-spell");
        family.DefineSpell(reading!)!.Effect.Should().BeOfType<EffectDef.Modal>()
            .Which.Should().Match<EffectDef.Modal>(
                modal => modal.Min == 2 && modal.Max == 2 && modal.Modes.Count == 4);
    }

    [Theory]
    [InlineData("Crush Contraband", 2)]
    [InlineData("Casualties of War", 5)]
    public void OptionalModesReadAndPrintWithTheirFullRange(string name, int maximum)
    {
        var (reading, line, card) = Read(name);
        var family = DefinitionGenerator.Readers.Single(f => f.Name == "modal-spell");

        reading.Should().NotBeNull();
        family.DefineSpell(reading!)!.Effect.Should().BeOfType<EffectDef.Modal>().Which.Should()
            .Match<EffectDef.Modal>(modal => modal.Min == 1 && modal.Max == maximum && modal.Modes.Count == maximum);
        LineText.Prints(family.TryRender(reading!)!, line.Text, card).Should().BeTrue();
    }

    // CR 601.2b: a choice that depends on the game is never read as one that does not, whatever the family's headers grow to.
    [Theory]
    [InlineData("you may choose both instead", 10)]
    [InlineData("choose any number instead", 1)]
    public void AHeaderWithAConditionIsNeverReadAsAPlainChoice(string condition, int least)
    {
        var cards = EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue)
            .Where(card => card.OracleText?.Contains(condition, StringComparison.OrdinalIgnoreCase) == true).ToList();

        cards.Should().HaveCountGreaterThanOrEqualTo(least);
        foreach (var card in cards)
        {
            PrintedLines.Of(card).Any(line => DefinitionGenerator.Readers.Single(f => f.Name == "modal-spell")
                .Read(card, line) is not null).Should().BeFalse(card.Name);
            if (NamedCardFactory.DeclaredDefinitionOf(card.Name) is { Faces: [{ Spell.Effect: EffectDef.Modal modal }] })
                modal.Limit.Should().NotBeNull(card.Name);
        }
    }

    [Fact]
    public void ALineWithOneUnreadModeIsRefused_AndTheModeIsNamed()
    {
        var card = new CardEntity
        {
            Name = "Probe Charm", TypeLine = "Instant", ManaCost = "{1}{R}", Layout = "normal",
            OracleText = "Choose one —\n• Destroy target artifact.\n• Sing to target creature.",
        };

        var result = DefinitionGenerator.Generate(card);

        result.Card.Should().BeNull();
        result.Refusals.Should().ContainSingle().Which.Should()
            .Contain("the mode \"• Sing to target creature.\" is not read whole as a spell");
    }
}
