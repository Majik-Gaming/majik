using System.Text.RegularExpressions;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardData;

/// <summary>CR 702.137. Reads the printed spectacle mana price from oracle text.</summary>
public static class SpectacleBinder
{
    // "Spectacle {R}" — captures the cost expression inside the braces.
    // Tolerant of multi-symbol costs ({1}{R}, {W/B}, etc.) by allowing
    // any non-newline character before the closing paren.
    private static readonly Regex _spectacleLine = new(
        @"Spectacle\s+(?<cost>(?:\{[^}]+\})+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>
    /// Try to extract the spectacle cost from <paramref name="oracleText"/>.
    /// </summary>
    /// <param name="oracleText">Full oracle text of the card.</param>
    /// <param name="cost">On success, the parsed spectacle mana cost.</param>
    /// <returns><c>true</c> if a spectacle clause was found.</returns>
    public static bool TryParseCost(string? oracleText, out ManaCost cost)
    {
        cost = ManaCost.Zero;
        if (string.IsNullOrWhiteSpace(oracleText)) return false;
        var m = _spectacleLine.Match(oracleText);
        if (!m.Success) return false;
        cost = ManaCost.Parse(m.Groups["cost"].Value);
        return true;
    }

}
