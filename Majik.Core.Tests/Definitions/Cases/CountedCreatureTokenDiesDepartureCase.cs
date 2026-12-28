using System.Text.RegularExpressions;

namespace Majik.Core.Tests.Definitions.Cases;

// CR 603.6c, 700.4: the count is set as the ability resolves. It does not change when the death triggers it.
internal sealed partial class CountedCreatureTokenDiesDepartureCase : DepartureCase.LineRule
{
    [GeneratedRegex(@"^When(?:ever)? (?<self>.+?) (?:dies|is put into a graveyard from the battlefield), create X "
        + @"(?:tapped )?[0-9]+/[1-9][0-9]* [^"".,]+ creature tokens(?: with [a-z][a-z, ]*)?"
        + @"(?: (?:with|and) ""This token can't block,""|,) where X is (?<count>[^.]+)\.(?: \([^)]*\))?$",
        RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    internal override DepartureFirings? Match(string face, string line)
    {
        if (!line.StartsWith("When", StringComparison.Ordinal)
            || Line().Match(line) is not { Success: true } match
            || !DepartureText.NamesSelf(face, match.Groups["self"].Value)) return null;
        var count = match.Groups["count"].Value;
        const string power = "'s power";
        const string counters = "the number of +1/+1 counters on ";
        return count is "its power" or "the number of creature cards in your graveyard"
            || count.EndsWith(power, StringComparison.Ordinal) && DepartureText.NamesSelf(face, count[..^power.Length])
            || count.StartsWith(counters, StringComparison.Ordinal) && DepartureText.NamesSelf(face, count[counters.Length..])
            ? DepartureFirings.Dies : null;
    }
}
