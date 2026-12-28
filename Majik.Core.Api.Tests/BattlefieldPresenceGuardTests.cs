using System.Text.RegularExpressions;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests;

[Trait("Category", "Guard")]
public sealed class BattlefieldPresenceGuardTests
{
    // Count lines by file. A zone tag also has legitimate identity and movement uses.
    private const string RawBattlefieldRead =
        @"\bZone\s*(?:(?:==|!=|:\s*(?:not\s+)?|is\s+(?:not\s+)?)\s*(?:\w+\.)*ZoneType\.Battlefield|is\s+(?:not\s+)?\(\s*(?:\w+\.)*ZoneType\.Battlefield)";
    private const string SelectorType = @"\b\w*Selector\s*$";

    [Theory]
    [InlineData("Filter: ZoneSelector { Zone: ZoneType.Battlefield, Filter: var filter }", false)]
    [InlineData("selector is OtherSelector { Filter: Kind { Name: var label }, Zone: not Zones.ZoneType.Battlefield }", false)]
    [InlineData("card is { Zone: ZoneType.Battlefield }", true)]
    [InlineData("card is Permanent { Zone: ZoneType.Battlefield }", true)]
    [InlineData("x.Zone == ZoneType.Battlefield", true)]
    [InlineData("Zone is ZoneType.Battlefield", true)]
    [InlineData("filter is ZoneSelector { Zone: ZoneType.Battlefield } && x.Zone == ZoneType.Battlefield", true)]
    [InlineData("filter is ZoneSelector { Filter: Permanent { Zone: ZoneType.Battlefield } }", true)]
    public void CountsLiveReadsAndSkipsSelectorZonePatterns(string line, bool expected) =>
        Assert.Equal(expected, CountsAsRawBattlefieldRead(line));

    [Fact]
    public void RawBattlefieldReadsOnlyFall()
    {
        var rises = Ratchet.Rises("raw-battlefield-reads", tree =>
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var project in new[] { "Majik.Core", "Majik.Core.Api", "Majik.Bot", "Majik.Server" })
            foreach (var (path, source) in tree.Sources([project], ".cs"))
            {
                var count = source.Split('\n').Count(CountsAsRawBattlefieldRead);
                if (count != 0) counts.Add(path, count);
            }
            return counts;
        });
        Assert.True(rises.Count == 0,
            "A phased-out permanent keeps its zone (CR 702.26d). Write card.IsPresentOnBattlefield where the rules ask whether "
            + "the object is there. Compare Zone only for the lifetime of a registration, tracked identity, a move or its record, "
            + "and give that line a row in ratchet-growth.tsv.\n" + string.Join('\n', rises));
    }

    private static bool CountsAsRawBattlefieldRead(string line)
    {
        if (!line.Contains("ZoneType.Battlefield", StringComparison.Ordinal)
            || line.Contains("bool IsPresentOnBattlefield", StringComparison.Ordinal)) return false;

        foreach (var read in Regex.EnumerateMatches(line, RawBattlefieldRead, RegexOptions.CultureInvariant))
            if (!IsSelectorZonePattern(line.AsSpan(), read.Index)) return true;
        return false;
    }

    private static bool IsSelectorZonePattern(ReadOnlySpan<char> line, int zone)
    {
        if (!line[(zone + "Zone".Length)..].TrimStart().StartsWith(":", StringComparison.Ordinal))
            return false;

        // A nested pattern owns its own properties, even inside a selector pattern.
        var nested = 0;
        for (var i = zone - 1; i >= 0; i--)
        {
            if (line[i] == '}') nested++;
            if (line[i] != '{') continue;
            if (nested == 0) return Regex.IsMatch(line[..i], SelectorType, RegexOptions.CultureInvariant);
            nested--;
        }
        return false;
    }
}
