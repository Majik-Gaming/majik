using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Xunit;

namespace Majik.Core.Tests.CardText;

/// <summary>The reading of a modal spell line: the frame reads the header and each mode as a whole one-line spell.</summary>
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
}
