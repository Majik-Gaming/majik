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

    [Fact]
    public void RawBattlefieldReadsOnlyFall()
    {
        var rises = Ratchet.Rises("raw-battlefield-reads", tree =>
        {
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var project in new[] { "Majik.Core", "Majik.Core.Api", "Majik.Bot", "Majik.Server" })
            foreach (var (path, source) in tree.Sources([project], ".cs"))
            {
                var count = source.Split('\n').Count(line =>
                    Regex.IsMatch(line, RawBattlefieldRead, RegexOptions.CultureInvariant)
                    && !line.Contains("bool IsPresentOnBattlefield", StringComparison.Ordinal));
                if (count != 0) counts.Add(path, count);
            }
            return counts;
        });
        Assert.True(rises.Count == 0, $"Use IsPresentOnBattlefield for rules presence.\n{string.Join('\n', rises)}");
    }
}
