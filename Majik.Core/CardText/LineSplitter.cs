using System.Text;
using System.Text.RegularExpressions;

namespace Majik.Core.CardText;

/// <summary>
/// The one splitter of printed text into lines (line-shape proof design, 6.3). A paragraph is a line (CR 113.2), with
/// reminder text removed (CR 207.2); the bullets of a modal paragraph belong to its header and make one line with it
/// (CR 700.2); a keyword list is one line however many keywords it lists (CR 702.1, #4917). Each line and each of its
/// parts is given its section (<see cref="SectionKind"/>).
/// </summary>
public static class LineSplitter
{
    private static readonly Regex Reminder = new(@"\([^()]*\)", RegexOptions.Compiled);
    private static readonly Regex Band = new(@"^LEVEL (?<band>\d+(?:-\d+|\+))$", RegexOptions.Compiled);
    private static readonly Regex ClassLevelUp = new(@"^(?<cost>.*): Level (?<level>\d+)$", RegexOptions.Compiled);
    private static readonly Regex ChapterMark = new(@"^(?<n>[IVX]+(?:, [IVX]+)*) — ", RegexOptions.Compiled);
    private static readonly Regex CaseMark = new(@"^(?<part>To solve|Solved) — ", RegexOptions.Compiled);
    private static readonly Regex ModeCostMark = new(@"^\+ (?<cost>(?:\{[^}]+\})+) — ", RegexOptions.Compiled);
    private static readonly Regex StationMark = new(@"^(STATION \d|\d+\+\s*\|)", RegexOptions.CultureInvariant);
    private static readonly Regex EntryAnchorHeader = new(
        @"^As .+ enters, choose (?<first>[A-Z][a-z]+) or (?<second>[A-Z][a-z]+)\.$", RegexOptions.CultureInvariant);

    /// <summary>Whether a paragraph is a Saga chapter ability, "I — ..." or "II, III — ..." (CR 715.2).</summary>
    public static bool IsChapter(string paragraph) => ChapterMark.IsMatch(paragraph);

    // CR 722.2a: later paragraphs within the station section are conditional as well.
    internal static bool IsStationBoundary(string paragraph) =>
        paragraph.Length > 0 && (paragraph[0] == 'S' || char.IsDigit(paragraph[0])) && StationMark.IsMatch(paragraph);

    /// <summary>The cost a class level bar prints, "{1}{R}" of "{1}{R}: Level 2" (CR 717.2); null for any other line.</summary>
    internal static string? LevelBarCost(string paragraph) =>
        ClassLevelUp.Match(paragraph) is { Success: true } bar ? bar.Groups["cost"].Value : null;

    internal static string WithoutReminderText(string paragraph) => Reminder.Replace(paragraph, "").Trim();

    /// <summary>
    /// The text of the abilities a card has of its own from the start (CR 113.1-113.3), for a binder that reads the whole
    /// text: reminder text removed (CR 207.2), every quoted ability emptied, because it is the ability of the object it
    /// is given to and not of the card that prints it, and no line of a section (a later Class level, a level band, a
    /// Saga chapter, a Case part, a mode cost), which holds only in its state (#5983). A removed quotation keeps its
    /// quotation marks and the period it ended with, so no two sentences are read as one.
    /// </summary>
    internal static string OwnAbilityText(string? oracle, bool isClass = false) =>
        string.Join('\n', OwnAbilityLines(Lines(oracle, isClass)).Select(static paragraph => paragraph.Text));

    internal static IEnumerable<(PrintedLine Occurrence, string Text)> OwnAbilityLines(IEnumerable<PrintedLine> printed) => printed
        .Where(static line => !line.IsAnchoredChoice
            && (line.Section.Kind == SectionKind.None || line.Section is { Kind: SectionKind.ClassLevel, Label: "1" }))
        .Select(static line => (Occurrence: line, Text: line.IsModal
            ? string.Join(' ', line.Parts.Select(OwnText).Where(static text => text.Length != 0))
            : OwnText(line.Parts[0])))
        .Where(static paragraph => paragraph.Text.Length != 0);

    private static string OwnText(LinePart part) =>
        (part.Context & ~PrintedParagraphContext.Quotation) == 0 ? part.UnquotedText ?? part.Text : "";

    /// <summary>The paragraphs of rules text, reminder text removed, empty ones dropped.</summary>
    public static IReadOnlyList<string> Paragraphs(string? oracle)
    {
        var paragraphs = new List<string>();
        if (string.IsNullOrWhiteSpace(oracle)) return paragraphs;
        // Taken from the whole text first: the card data breaks one reminder across two lines (Those Old Scientists).
        foreach (var raw in Reminder.Replace(oracle, "").Split('\n'))
        {
            var text = raw.Trim();
            if (text.Length > 0) paragraphs.Add(text);
        }
        return paragraphs;
    }

    /// <summary>The paragraphs of rules text as its lines take them, the one grouping rule: a bullet belongs to the
    /// paragraph before it, the header of the mode or entry choice (CR 700.2, 614.12c); any other paragraph stands alone.</summary>
    internal static IReadOnlyList<IReadOnlyList<string>> Groups(string? oracle)
    {
        var groups = new List<List<string>>();
        foreach (var paragraph in Paragraphs(oracle))
        {
            if (paragraph.StartsWith('•') && groups.Count > 0) groups[^1].Add(paragraph);
            else groups.Add([paragraph]);
        }
        return groups;
    }

    /// <summary>The text of one line: its paragraphs, in order.</summary>
    internal static string TextOf(IReadOnlyList<string> group) => string.Join(' ', group);

    /// <summary>The lines of one text, numbered from <paramref name="firstNumber"/>. <paramref name="isClass"/> is
    /// whether the card is a Class, whose level lines set the section of what follows (CR 717.2).</summary>
    public static IReadOnlyList<PrintedLine> Lines(string? oracle, bool isClass = false, string? face = null, int firstNumber = 1) =>
        Classify(oracle, isClass, face, firstNumber, source: null);

    internal static IReadOnlyList<PrintedLine> Classify(
        string? oracle, bool isClass, string? face, int firstNumber, PrintedLines.Source? source)
    {
        var groups = Groups(oracle);
        var lines = new List<PrintedLine>(groups.Count);
        var band = "";
        var level = isClass ? "1" : "";
        var scope = new ParagraphScope();
        foreach (var group in groups)
        {
            var header = group[0];
            // CR 113.1a, 711.2 and 717.2: a quoted section cannot set the source's band or level.
            if (!scope.InQuotation)
            {
                if (Band.Match(header) is { Success: true } b) band = b.Groups["band"].Value;
                if (isClass && ClassLevelUp.Match(header) is { Success: true } up) level = up.Groups["level"].Value;
            }
            var section = SectionOf(header, band, level);
            var parts = new LinePart[group.Count];
            parts[0] = scope.Read(header, section);
            var anchors = EntryAnchors(group);
            for (var i = 1; i < group.Count; i++)
            {
                var text = group[i];
                var partSection = anchors is { } words
                    ? new LineSection(SectionKind.Anchor, i == 1 ? words.First : words.Second)
                    : new LineSection(SectionKind.Mode, i.ToString(System.Globalization.CultureInfo.InvariantCulture));
                parts[i] = scope.Read(text, partSection);
            }
            lines.Add(new PrintedLine(firstNumber + lines.Count, TextOf(group), section, Array.AsReadOnly(parts), face)
            { Source = source });
        }
        return lines;
    }

    private static (string First, string Second)? EntryAnchors(IReadOnlyList<string> group)
    {
        if (group.Count != 3 || !group[0].StartsWith("As ", StringComparison.Ordinal)
            || !group[0].Contains(" enters, choose ", StringComparison.Ordinal)
            || EntryAnchorHeader.Match(group[0]) is not { Success: true } match) return null;
        var first = match.Groups["first"].Value;
        var second = match.Groups["second"].Value;
        return first != second && group[1].StartsWith($"• {first} — ", StringComparison.Ordinal)
            && group[2].StartsWith($"• {second} — ", StringComparison.Ordinal) ? (first, second) : null;
    }

    private struct ParagraphScope
    {
        private PrintedParagraphContext _threshold;
        private bool _stationAbility;
        private ParagraphQuotation _quotation;

        internal readonly bool InQuotation => _quotation.InQuotation;

        internal LinePart Read(string text, LineSection section)
        {
            var quoted = InQuotation;
            if (!quoted && _threshold != PrintedParagraphContext.Station)
            {
                _stationAbility |= text == "Station";
                // CR 722.2: standalone Station or an explicit STATION header identifies a station threshold.
                // The same number-plus-pipe notation can also mark a result of a die roll.
                if (IsStationBoundary(text)) _threshold = _stationAbility || text[0] == 'S'
                    ? PrintedParagraphContext.Station : PrintedParagraphContext.NumericThreshold;
            }
            var context = _threshold;
            if (quoted) context |= PrintedParagraphContext.Quotation;
            var quotation = _quotation.Read(text, captureText: true);
            return new LinePart(text, section)
            {
                Context = context,
                QuotedPrefixLength = quotation.PrefixLength,
                UnquotedText = quotation.UnquotedText,
                Quotations = quotation.Quotations ?? [],
            };
        }
    }

    /// <summary>Tracks text granted inside nested quotations across printed paragraphs (CR 113.2c).</summary>
    internal struct ParagraphQuotation
    {
        private int _paragraph;
        private Quote _quote;
        private Stack<Quote>? _outerQuotes;

        private readonly record struct Quote(char Closing, int Paragraph, int BodyStart);
        internal readonly record struct QuotationText(int PrefixLength, string? UnquotedText, IReadOnlyList<string>? Quotations);

        internal readonly bool InQuotation => _quote.Closing != '\0';

        internal void Read(string text) => Read(text, captureText: false);

        internal QuotationText Read(string text, bool captureText)
        {
            var paragraph = ++_paragraph;
            var quoted = InQuotation;

            var firstQuote = text.AsSpan().IndexOfAny('"', '“', '”');
            if (firstQuote < 0)
                return new(0, captureText && quoted ? "" : null, null);
            var own = captureText ? new StringBuilder(text.Length) : null;
            if (!quoted) own?.Append(text.AsSpan(0, firstQuote));
            List<string>? quotations = null;
            var quotedPrefixLength = 0;
            for (var i = firstQuote; i < text.Length; i++)
            {
                var mark = text[i];
                if (InQuotation && mark == _quote.Closing && (mark != '"' || !StartsNestedStraightQuote(text, i)))
                {
                    var start = captureText ? CollectQuotation(text, paragraph, i, _quote, ref quotations) : 0;
                    _quote = _outerQuotes is { Count: > 0 } outer ? outer.Pop() : default;
                    if (!InQuotation)
                    {
                        if (quoted && quotedPrefixLength == 0) quotedPrefixLength = i + 1;
                        if (start > 0 && text[i - 1] == '.') own?.Append('.');
                    }
                }
                else if (mark is '"' or '“')
                {
                    if (InQuotation) (_outerQuotes ??= new Stack<Quote>()).Push(_quote);
                    else own?.Append("\"\"");
                    _quote = new Quote(mark == '“' ? '”' : '"', paragraph, i + 1);
                }
                else if (!InQuotation) own?.Append(mark);
            }
            if (captureText && InQuotation)
            {
                CollectQuotation(text, paragraph, text.Length, _quote, ref quotations);
                if (_outerQuotes is { } outer)
                    foreach (var quote in outer)
                        CollectQuotation(text, paragraph, text.Length, quote, ref quotations);
            }
            return new(quotedPrefixLength, own?.ToString().Trim(), quotations?.AsReadOnly());
        }

        // Straight marks share a glyph. A mark at a word boundary followed by rules text
        // opens a nested quotation, as in an ability granting a token with "Flying".
        private static bool StartsNestedStraightQuote(string text, int at) =>
            at + 1 < text.Length
                && (at == 0 || char.IsWhiteSpace(text[at - 1]))
                && (char.IsLetterOrDigit(text[at + 1]) || text[at + 1] is '{' or '~' or '“');

        private static int CollectQuotation(string text, int paragraph, int end, Quote quote, ref List<string>? quotations)
        {
            var start = quote.Paragraph == paragraph ? quote.BodyStart : 0;
            var body = text.AsSpan(start, end - start).Trim();
            if (!body.IsEmpty) (quotations ??= []).Add(body.ToString());
            return start;
        }
    }

    // What stands closest wins: a chapter, a case part and a per-mode cost are the line's own; then the level of a Class and
    // the band of a leveler, which hold every line until the next.
    private static LineSection SectionOf(string header, string band, string level)
    {
        if (ChapterMark.Match(header) is { Success: true } chapter) return new(SectionKind.Chapter, chapter.Groups["n"].Value);
        if (CaseMark.Match(header) is { Success: true } part) return new(SectionKind.Case, part.Groups["part"].Value);
        if (ModeCostMark.Match(header) is { Success: true } cost) return new(SectionKind.ModeCost, cost.Groups["cost"].Value);
        if (level.Length > 0) return new(SectionKind.ClassLevel, level);
        if (band.Length > 0) return new(SectionKind.LevelBand, band);
        return LineSection.None;
    }
}
