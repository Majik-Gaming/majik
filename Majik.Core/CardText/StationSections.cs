using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Definitions;

namespace Majik.Core.CardText;

/// <summary>A printed line under a station symbol (CR 722.2a): the line, the symbol's number, the words after the
/// symbol and whether the line is the symbol's own.</summary>
internal sealed record StationLine(PrintedLine Line, int Counters, string Body, bool IsSymbol);

/// <summary>
/// CR 722 — the station sections of a card with one face: each symbol "N+ |" with every paragraph up to the next one,
/// and which symbol makes the permanent a creature (CR 722.2b). The number is the one the reminder names and must be a
/// printed symbol; without a reminder the card's only symbol is it. Anything else, and power and toughness with no such
/// symbol, is refused: the number is never inferred from the order of the symbols.
/// </summary>
internal sealed record StationSections(IReadOnlyList<StationLine> Lines, int? CreatureAt, StationCreature? Creature)
{
    private static readonly Regex Symbol = new(@"^(?<n>\d{1,2})\+\s*\|\s*(?<body>.*)$", RegexOptions.CultureInvariant);

    private static readonly Regex Reminder = new(@"artifact creature at (?<n>\d{1,2})\+", RegexOptions.CultureInvariant);

    /// <summary>The box the symbol of <paramref name="counters"/> has: the creature's, or none.</summary>
    internal StationCreature? BoxOf(int counters) => counters == CreatureAt ? Creature : null;

    /// <summary>Whether a permanent with the abilities under the symbol of <paramref name="counters"/> is by then a
    /// creature (CR 722.2a: it has them from that number on).</summary>
    internal bool IsCreatureAt(int counters) => CreatureAt is { } at && counters >= at;

    /// <summary>The sections of <paramref name="card"/>; null when it has no station line, no symbol, or the reason
    /// its sections do not fit together.</summary>
    internal static StationSections? Of(CardEntity card, out string? reason)
    {
        reason = null;
        if (!PrintedLines.IsStation(card.OracleText) || card.Faces.Count != 0 || !LineText.HasOneFace(card)) return null;

        var lines = new List<StationLine>();
        var counters = 0;
        var symbols = new List<int>();
        foreach (var line in PrintedLines.Of(card))
        {
            if (line.Number == 0 || (line.Context & PrintedParagraphContext.Station) == 0) continue;
            var mark = Symbol.Match(line.Text);
            if (mark.Success) counters = int.Parse(mark.Groups["n"].Value, CultureInfo.InvariantCulture);
            if (counters == 0)
            {
                reason = $"line {line.Number} is under a station symbol that is not written as \"N+ |\"";
                return null;
            }
            if (mark.Success)
            {
                if (symbols.Contains(counters))
                {
                    reason = $"line {line.Number} prints the station symbol {counters}+ a second time";
                    return null;
                }
                symbols.Add(counters);
            }
            lines.Add(new(line, counters, mark.Success ? mark.Groups["body"].Value : line.Text, mark.Success));
        }

        var named = Reminder.Match(card.OracleText!) is { Success: true } found
            ? int.Parse(found.Groups["n"].Value, CultureInfo.InvariantCulture) : (int?)null;
        if (card.Power is null && card.Toughness is null)
        {
            if (named is null) return new(lines, null, null);
            reason = $"its reminder names a creature at {named}+ and it has no power and toughness";
            return null;
        }
        if (!int.TryParse(card.Power, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var power)
            || !int.TryParse(card.Toughness, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var toughness))
        {
            reason = "its power and toughness are not numbers";
            return null;
        }
        if (named is { } at && !symbols.Contains(at))
        {
            reason = $"its reminder names a creature at {at}+ and it prints no such station symbol";
            return null;
        }
        if (named is null && symbols.Count != 1)
        {
            reason = $"it has power and toughness, no reminder that names the number and {symbols.Count} station symbols";
            return null;
        }
        return new(lines, named ?? symbols[0], new StationCreature(power, toughness));
    }

    /// <summary>The card as the line under a symbol reads it: the card with that line alone, and a creature when the
    /// permanent is one from the symbol's number on.</summary>
    internal CardEntity ReadingCardOf(CardEntity card, StationLine line) => new()
    {
        Name = card.Name,
        ManaCost = card.ManaCost,
        TypeLine = IsCreatureAt(line.Counters) ? CreatureType(card.TypeLine) : card.TypeLine,
        OracleText = line.Body,
        Power = IsCreatureAt(line.Counters) ? card.Power : null,
        Toughness = IsCreatureAt(line.Counters) ? card.Toughness : null,
        PrintedColorsJson = card.PrintedColorsJson,
        Layout = card.Layout,
    };

    private static string CreatureType(string typeLine) =>
        typeLine.IndexOf('—') is >= 0 and var dash
            ? $"{typeLine[..dash].TrimEnd()} Creature {typeLine[dash..]}" : typeLine + " Creature";
}
