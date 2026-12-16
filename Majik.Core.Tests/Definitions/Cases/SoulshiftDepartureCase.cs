using System.Text.RegularExpressions;

namespace Majik.Core.Tests.Definitions.Cases;

// Each printed instance fires, including during a sacrifice (CR 702.46a–b).
internal sealed partial class SoulshiftDepartureCase : DepartureCase.LineRule
{
    [GeneratedRegex(@"^Soulshift [0-9]+(?:, soulshift [0-9]+)*(?: \([^()]*\))?$", RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    private static int Instances(string line)
    {
        if (!line.StartsWith("Soulshift ", StringComparison.Ordinal) || !Line().IsMatch(line)) return 0;
        var reminder = line.IndexOf('(');
        var keywords = reminder < 0 ? line.AsSpan() : line.AsSpan(0, reminder);
        return 1 + keywords.Count(',');
    }

    internal override DepartureFirings? Match(string face, string line)
    {
        var count = Instances(line);
        return count == 0 ? null : new DepartureFirings(count, count, 0);
    }
}
