using System.Text.RegularExpressions;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardData;

/// <summary>CR 702.138a — a printed escape cost: its mana and how many other
/// cards of the graveyard it exiles.</summary>
public sealed record EscapeDescriptor(ManaCost ManaCost, int ExileCount);

/// <summary>
/// Reads the printed kicker (CR 702.33a) cost from a card's oracle text when a
/// deck card is built, so the priority prompt can offer it (CR 601.2b) without
/// per-card wiring. Only one kicker mana cost ("Kicker {1}{B}") is read:
/// anything else (a non-mana kicker, two kicker costs, multikicker) returns null.
/// </summary>
public static class PrintedCastCostParser
{
    // CR 702.157a, 702.175a. The fixed mana form used by the printed pool.
    private static readonly Regex FixedManaSymbols = new(@"\A(?:\{(?:[0-9]+|[WUBRGCS])\})+\z");

    internal static ManaCost? Offspring(string? parameter) => FixedMana(parameter);

    internal static ManaCost? FixedMana(string? parameter) =>
        parameter is not null && FixedManaSymbols.IsMatch(parameter) ? ManaCost.Parse(parameter) : null;

    private static readonly Regex KickerLine = new(
        @"^Kicker ((?:\{[^}]+\})+)\s*(?:\(.*)?$", RegexOptions.Multiline | RegexOptions.CultureInvariant);

    /// <summary>CR 702.33a — the kicker mana cost, or null.</summary>
    // "Escape—{3}{B}, Exile five other cards from your graveyard."
    private static readonly Regex EscapeLine = new(
        @"^Escape\s*[—\-–]\s*((?:\{[^}]+\})+),\s*Exile (an?|one|two|three|four|five|six|seven|eight|nine|ten|\d+) other cards? from your graveyard\.",
        RegexOptions.Multiline | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>
    /// CR 702.138a — the printed escape cost ("Escape—[mana], Exile N other
    /// cards from your graveyard."), or null. A cost that exiles something
    /// else (Nethergoyf's "any number of other cards ... with four or more
    /// card types among them") is not this shape and gives null.
    /// </summary>
    public static EscapeDescriptor? Escape(string? oracle)
    {
        if (string.IsNullOrEmpty(oracle)) return null;
        var m = EscapeLine.Match(oracle.Replace("\r", ""));
        if (!m.Success) return null;
        var count = m.Groups[2].Value.ToLowerInvariant() switch
        {
            "a" or "an" or "one" => 1, "two" => 2, "three" => 3, "four" => 4, "five" => 5,
            "six" => 6, "seven" => 7, "eight" => 8, "nine" => 9, "ten" => 10,
            var digits => int.Parse(digits, System.Globalization.CultureInfo.InvariantCulture),
        };
        return count > 0 ? new EscapeDescriptor(ManaCost.Parse(m.Groups[1].Value), count) : null;
    }

    public static ManaCost? Kicker(string? oracle)
    {
        if (string.IsNullOrEmpty(oracle)) return null;
        var m = KickerLine.Match(oracle.Replace("\r", ""));
        return m.Success ? ManaCost.Parse(m.Groups[1].Value) : null;
    }

    /// <summary>CR 702.137a — the spectacle cost ("Spectacle {R}"), or null.
    /// Read with the same rule as <see cref="SpectacleBinder"/>.</summary>
    public static ManaCost? Spectacle(string? oracle) =>
        SpectacleBinder.TryParseCost(oracle, out var cost) ? cost : null;

    private static readonly Regex HarmonizeLine = new(
        @"^Harmonize ((?:\{[^}]+\})+)\s*(?:\(.*)?$", RegexOptions.Multiline | RegexOptions.CultureInvariant);

    /// <summary>CR 702.180a — the harmonize cost ("Harmonize {5}{U}"), or null.</summary>
    public static ManaCost? Harmonize(string? oracle)
    {
        if (string.IsNullOrEmpty(oracle)) return null;
        var m = HarmonizeLine.Match(oracle.Replace("\r", ""));
        return m.Success ? ManaCost.Parse(m.Groups[1].Value) : null;
    }
}
