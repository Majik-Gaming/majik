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
    private static readonly Regex StationMark = new(@"^(STATION \d|\d+\+ \|)", RegexOptions.CultureInvariant);

    /// <summary>Whether a paragraph is a Saga chapter ability, "I — ..." or "II, III — ..." (CR 714.2).</summary>
    public static bool IsChapter(string paragraph) => ChapterMark.IsMatch(paragraph);

    // CR 721.2: later paragraphs within the station section are conditional as well.
    internal static bool IsStationBoundary(string paragraph) =>
        paragraph.Length > 0 && (paragraph[0] == 'S' || char.IsDigit(paragraph[0])) && StationMark.IsMatch(paragraph);

    /// <summary>The cost a class level bar prints, "{1}{R}" of "{1}{R}: Level 2" (CR 716.2); null for any other line.</summary>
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
        .Where(static line => line.Section.Kind == SectionKind.None || line.Section is { Kind: SectionKind.ClassLevel, Label: "1" })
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
    /// paragraph before it, the header of the mode choice (CR 700.2); any other paragraph stands alone.</summary>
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
    /// whether the card is a Class, whose level lines set the section of what follows (CR 716.2).</summary>
    public static IReadOnlyList<PrintedLine> Lines(string? oracle, bool isClass = false, string? face = null, int firstNumber = 1)
    {
        var groups = Groups(oracle);
        var lines = new List<PrintedLine>(groups.Count);
        var band = "";
        var level = isClass ? "1" : "";
        var scope = new ParagraphScope();
        foreach (var group in groups)
        {
            var header = group[0];
            if (Band.Match(header) is { Success: true } b) band = b.Groups["band"].Value;
            if (isClass && ClassLevelUp.Match(header) is { Success: true } up) level = up.Groups["level"].Value;
            var section = SectionOf(header, band, level);
            var parts = new LinePart[group.Count];
            parts[0] = scope.Read(header, section);
            for (var i = 1; i < group.Count; i++)
            {
                var text = group[i];
                var mode = new LineSection(SectionKind.Mode, i.ToString(System.Globalization.CultureInfo.InvariantCulture));
                parts[i] = scope.Read(text, mode);
            }
            lines.Add(new PrintedLine(firstNumber + lines.Count, TextOf(group), section, parts, face));
        }
        return lines;
    }

    private struct ParagraphScope
    {
        private PrintedParagraphContext _threshold;
        private bool _stationAbility;
        private bool _straightQuote;
        private int _curlyDepth;

        private readonly bool InQuotation => _straightQuote || _curlyDepth > 0;

        internal LinePart Read(string text, LineSection section)
        {
            var quoted = InQuotation;
            if (!quoted && _threshold != PrintedParagraphContext.Station)
            {
                _stationAbility |= text == "Station";
                // CR 721.2: standalone Station or an explicit STATION header identifies a station threshold.
                // The same number-plus-pipe notation can also mark a result of a die roll.
                if (IsStationBoundary(text)) _threshold = _stationAbility || text[0] == 'S'
                    ? PrintedParagraphContext.Station : PrintedParagraphContext.NumericThreshold;
            }
            var context = _threshold;
            if (quoted) context |= PrintedParagraphContext.Quotation;

            var firstQuote = text.AsSpan().IndexOfAny('"', '“', '”');
            if (firstQuote < 0)
                return new LinePart(text, section) { Context = context, UnquotedText = quoted ? "" : null };
            var own = new StringBuilder(text.Length);
            if (!quoted) own.Append(text.AsSpan(0, firstQuote));
            List<string>? quotations = null;
            var quoteStart = quoted ? 0 : -1;
            var quotedPrefixLength = 0;
            for (var i = firstQuote; i < text.Length; i++)
            {
                var wasQuoted = InQuotation;
                switch (text[i])
                {
                    case '"': _straightQuote = !_straightQuote; break;
                    case '“': _curlyDepth++; break;
                    case '”' when _curlyDepth > 0: _curlyDepth--; break;
                }
                if (quoted && quotedPrefixLength == 0 && !InQuotation) quotedPrefixLength = i + 1;
                if (!wasQuoted && InQuotation)
                {
                    own.Append("\"\"");
                    quoteStart = i + 1;
                }
                else if (!wasQuoted) own.Append(text[i]);
                else if (!InQuotation)
                {
                    if (quoteStart < i) (quotations ??= []).Add(text[quoteStart..i].Trim());
                    if (quoteStart > 0 && i > 0 && text[i - 1] == '.') own.Append('.');
                    quoteStart = -1;
                }
            }
            if (quoteStart >= 0 && quoteStart < text.Length)
                (quotations ??= []).Add(text[quoteStart..].Trim());
            return new LinePart(text, section)
            {
                Context = context,
                QuotedPrefixLength = quotedPrefixLength,
                UnquotedText = own.ToString().Trim(),
                Quotations = quotations ?? [],
            };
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
