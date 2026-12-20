using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Xunit;

namespace Majik.Core.Tests.CardText;

[Trait("Category", "Guard")]
public sealed class PrintedParagraphScopeTests
{
    private const string EntryCounters = "Dragons you control enter with an additional +1/+1 counter on them.";
    private const string GroupKeyword = "Creatures you control have haste.";
    private const string UpkeepExile = "At the beginning of your upkeep, exile the top card of your library. You may play that card this turn.";

    public static TheoryData<string, string, string> ScopedParagraphs()
    {
        var cases = new TheoryData<string, string, string>();
        foreach (var text in new[] { EntryCounters, GroupKeyword, UpkeepExile })
        {
            cases.Add("station threshold", text, "7+ | This permanent is a creature.\n" + text);
            cases.Add("station section", text, "STATION 7+\n" + text);
            cases.Add("text on a station threshold", text, "7+ | " + text);
            cases.Add("curly quotation", text, "Target creature gains “Flying.\n" + text + "\nVigilance.”");
            cases.Add("straight quotation", text, "Target creature gains \"Flying.\n" + text + "\nVigilance.\"");
            cases.Add("closing quotation", text, "Target creature gains “Flying.\n" + text + "”");
            cases.Add("closing straight quotation before an instruction", text,
                "{T}: This creature gains \"Flying.\n" + text + "\" Activate only as a sorcery.");
            cases.Add("closing curly quotation before an instruction", text,
                "{T}: This creature gains “Flying.\n" + text + "” Activate only as a sorcery.");
            cases.Add("modal bullet", text, "Choose one —\n• " + text + "\n• Draw a card.");
            cases.Add("mode cost", text, "+ {2} — " + text);
            cases.Add("mode cost in a modal paragraph", text, "Choose one —\n• + {2} — " + text + "\n• Draw a card.");
            cases.Add("Case", text, "Solved — " + text);
            cases.Add("Saga", text, "II, III — " + text);
        }
        return cases;
    }

    [Theory]
    [InlineData(EntryCounters)]
    [InlineData(GroupKeyword)]
    [InlineData(UpkeepExile)]
    public void AStandaloneParagraphHasOneOccurrenceAndRepeatedParagraphsKeepTheirNumbers(string text)
    {
        var card = Host(text);
        Assert.Equal(1, LineText.UnconditionalParagraph(card, text)?.Number);
        Assert.Null(LineText.UnconditionalParagraph(Host("Draw a card."), text));

        card.OracleText = text + "\n" + text;
        Assert.Equal([1, 2], PrintedLines.Of(card).Where(line => line.Text == text).Select(line => line.Number));
        Assert.NotNull(LineText.UnconditionalParagraph(card, text));
    }

    [Theory]
    [MemberData(nameof(ScopedParagraphs))]
    public void DetachedOrAmbiguousTextCannotEstablishAnUnconditionalOccurrence(string scope, string text, string scoped)
    {
        Assert.Null(LineText.UnconditionalParagraph(Host(scoped), text));
        Assert.True(LineText.UnconditionalParagraph(Host(text + "\n" + scoped), text) is null, scope);
        Assert.True(LineText.UnconditionalParagraph(Host(scoped + "\n" + text), text) is null, scope);
    }

    [Fact]
    public void TheEntryCounterReaderUsesTheVerifiedPrintedOccurrence()
    {
        var family = new AdditionalEntryCountersFamily();
        Assert.NotNull(family.Read(Host(EntryCounters), EntryCounters));
        Assert.Null(family.Read(Host(EntryCounters + "\nSolved — " + EntryCounters), EntryCounters));
        Assert.Null(family.Read(Host("Target creature gains “Flying.\n" + EntryCounters + "\nVigilance.”"), EntryCounters));
        Assert.Null(family.Read(Host(EntryCounters + "\n{T}: This creature gains “Flying.\n" + EntryCounters +
            "” Activate only as a sorcery."), EntryCounters));
    }

    [Fact]
    public void AnUnrelatedClosedQuotationCanPrecedeAnOrdinaryParagraph()
    {
        var card = Host("{T}: This creature gains “Flying.\nVigilance.” Activate only as a sorcery.\n" + GroupKeyword);
        var lines = PrintedLines.Of(card);
        Assert.Equal("Vigilance.” Activate only as a sorcery.", lines[2].Text);
        Assert.Equal(PrintedParagraphContext.Quotation, lines[2].Context);
        Assert.Equal(PrintedParagraphContext.None, lines[3].Context);
        Assert.Equal(3, LineText.UnconditionalParagraph(card, GroupKeyword)?.Number);
    }

    [Fact]
    public void ADieRollResultDoesNotBecomeAStationSection()
    {
        var card = EmbeddedCardRepository.Shared.GetByName("Diviner's Portent")!;
        var highRoll = Assert.Single(PrintedLines.Of(card), line => line.Text.StartsWith("15+ | ", StringComparison.Ordinal));
        Assert.Equal(PrintedParagraphContext.NumericThreshold, highRoll.Context);
        Assert.Null(LineText.UnconditionalParagraph(card, highRoll.RecordText));

        var station = Host("Station\n8+ | Flying.\n" + GroupKeyword);
        var lines = PrintedLines.Of(station);
        Assert.Equal(PrintedParagraphContext.None, lines[1].Context);
        Assert.Equal(PrintedParagraphContext.Station, lines[2].Context);
        Assert.Equal(PrintedParagraphContext.Station, lines[3].Context);
        Assert.Null(LineText.UnconditionalParagraph(station, GroupKeyword));
    }

    [Fact]
    public void EachModeKeepsItsContextAndAStationMarkerInsideAQuoteStaysInsideIt()
    {
        var card = Host("Target creature gains “Choose one —\n• STATION 7+\n• Draw a card.”\n" + GroupKeyword);
        var lines = PrintedLines.Of(card);
        var modal = lines[1];
        Assert.True(modal.IsModal);
        Assert.Equal([SectionKind.None, SectionKind.Mode, SectionKind.Mode], modal.Parts.Select(part => part.Section.Kind));
        Assert.Equal([PrintedParagraphContext.None, PrintedParagraphContext.Quotation, PrintedParagraphContext.Quotation],
            modal.Parts.Select(part => part.Context));
        Assert.Equal(PrintedParagraphContext.None, lines[2].Context);
        Assert.Equal(2, LineText.UnconditionalParagraph(card, GroupKeyword)?.Number);
    }

    [Fact]
    public void AStationContinuationCanAlsoBelongToAQuotation()
    {
        var card = Host("STATION 7+\nTarget creature gains “Flying.\n" + GroupKeyword + "”\nDraw a card.");
        var lines = PrintedLines.Of(card);
        Assert.Equal([1, 2, 3, 4], lines.Skip(1).Select(line => line.Number));
        Assert.Equal(PrintedParagraphContext.Station, lines[2].Context);
        Assert.Equal(PrintedParagraphContext.Station | PrintedParagraphContext.Quotation, lines[3].Context);
        Assert.Equal(PrintedParagraphContext.Station, lines[4].Context);
        Assert.All(lines.Skip(1), line => Assert.Equal(SectionKind.None, line.Section.Kind));
    }

    [Theory]
    [InlineData("LEVEL 2-3", "", false, SectionKind.None, "")]
    [InlineData("LEVEL 2+", "LEVEL 1-2\n", false, SectionKind.LevelBand, "1-2")]
    [InlineData("{G}: Level 3", "{G}: Level 2\n", true, SectionKind.ClassLevel, "2")]
    public void AQuotedSectionDoesNotChangeTheSourcesSection(string quoted, string before, bool isClass,
        SectionKind kind, string label)
    {
        var lines = LineSplitter.Lines(before + $"Target creature gains “Flying.\n{quoted}\nVigilance.”\nWard {{2}}", isClass);
        Assert.Equal(PrintedParagraphContext.Quotation, lines[^3].Context);
        Assert.Equal(PrintedParagraphContext.None, lines[^1].Context);
        Assert.Equal(new LineSection(kind, label), lines[^1].Section);
    }

    [Theory]
    [InlineData("STATION 7+\n")]
    [InlineData("Target creature gains “Flying.\n")]
    public void StationAndQuotationContextCannotCrossFromOneFaceToAnother(string frontPrefix)
    {
        var card = new CardEntity
        {
            Name = "Front // Back",
            TypeLine = "Artifact // Enchantment",
            Faces =
            [
                new("Front", TypeLine: "Artifact", OracleText: frontPrefix + GroupKeyword),
                new("Back", TypeLine: "Enchantment", OracleText: GroupKeyword),
            ],
        };

        var lines = PrintedLines.Of(card).Where(line => line.Text == GroupKeyword).ToArray();
        Assert.Equal(["Front", "Back"], lines.Select(line => line.Face));
        Assert.Equal([2, 3], lines.Select(line => line.Number));
        Assert.Null(LineText.UnconditionalParagraph(card, lines[0].RecordText));
        Assert.Equal(3, LineText.UnconditionalParagraph(card, lines[1].RecordText)?.Number);
        Assert.Null(LineText.UnconditionalParagraph(card, GroupKeyword));
    }

    private static CardEntity Host(string oracle) => new() { Name = "Fixture", TypeLine = "Artifact", OracleText = oracle };
}
