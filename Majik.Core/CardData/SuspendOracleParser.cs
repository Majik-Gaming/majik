using System.Globalization;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Costs;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardData;

/// <summary>CR 702.62a: reads a printed, fixed suspend cost.</summary>
public static class SuspendOracleParser
{
    internal const string Prefix = "Suspend ";

    public static SuspendAlternativeCost? TryParse(string? oracleText)
    {
        if (oracleText is null || !oracleText.Contains(Prefix, StringComparison.Ordinal)) return null;

        foreach (var line in oracleText.Split('\n'))
        {
            var bare = LineText.Bare(line);
            if (bare.StartsWith(Prefix, StringComparison.Ordinal)
                && ReadParameters(bare[Prefix.Length..]) is { } printed)
                return new SuspendAlternativeCost(printed.Count, ManaCost.Parse(printed.Mana));
        }

        return null;
    }

    internal static (int Count, string Mana)? ReadParameters(string parameters)
    {
        var dash = parameters.IndexOf('—');
        if (dash <= 0 || !int.TryParse(parameters.AsSpan(0, dash), NumberStyles.None, CultureInfo.InvariantCulture, out var count)
            || count <= 0 || !parameters.AsSpan(0, dash).SequenceEqual(count.ToString(CultureInfo.InvariantCulture)))
            return null;

        var mana = parameters[(dash + 1)..];
        return ManaCostFamily.IsFixedCost(mana) ? (count, mana) : null;
    }

    internal static string Parameters(int count, string mana) =>
        count.ToString(CultureInfo.InvariantCulture) + "—" + mana;
}
