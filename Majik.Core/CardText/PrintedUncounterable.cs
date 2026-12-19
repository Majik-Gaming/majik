using System.Text.RegularExpressions;

namespace Majik.Core.CardText;

/// <summary>CR 101.2, 113.6g, 701.6a. Reads the complete static ability of a spell.</summary>
internal static class PrintedUncounterable
{
    private static readonly Regex Quotations = new(@"""[^""]*""|“[^”]*”", RegexOptions.CultureInvariant);

    internal static bool IsWording(string text) =>
        text is "This spell can't be countered." or "This spell can’t be countered.";

    internal static bool Reads(string? oracleText, bool isClass = false) =>
        ParagraphIndex(oracleText, isClass) >= 0;

    // Keep every other paragraph's raw text so the template still has to account for it.
    internal static string WithoutAbility(string text)
    {
        var index = ParagraphIndex(text);
        return index < 0 ? text : string.Join('\n', text.Split('\n').Where((_, i) => i != index));
    }

    private static int ParagraphIndex(string? oracleText, bool isClass = false)
    {
        if (oracleText?.Contains("This spell can", StringComparison.Ordinal) != true) return -1;

        // Blank quotations while preserving the positions of the raw paragraphs.
        var unquoted = Quotations.Replace(oracleText, quote => Regex.Replace(quote.Value, @"[^\r\n]", " "));
        if (!LineSplitter.Lines(unquoted, isClass).TakeWhile(line => !LineSplitter.IsStationBoundary(line.Text)
                && LineSplitter.LevelBarCost(line.Text) is null)
            .Any(line => LineText.IsUnconditional(line) && IsWording(line.Text)))
            return -1;

        var paragraphs = unquoted.Split('\n');
        var index = Array.FindIndex(paragraphs, paragraph => IsWording(LineSplitter.WithoutReminderText(paragraph)));
        return index >= 0 && index == Array.FindLastIndex(paragraphs,
            paragraph => IsWording(LineSplitter.WithoutReminderText(paragraph))) ? index : -1;
    }
}
