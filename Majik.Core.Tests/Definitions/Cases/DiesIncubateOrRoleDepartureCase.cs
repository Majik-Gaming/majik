using System.Text.RegularExpressions;
using Majik.Core.CardText;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>CR 603.6c, 603.10a, 700.4, 701.53a. A death trigger that incubates, or hands a Role to a creature you
/// control, sees its own object die, whether or not there is a creature to take the Role.</summary>
internal sealed partial class DiesIncubateOrRoleDepartureCase : DepartureCase.LineRule
{
    [GeneratedRegex(@"^When (?<self>.+?) dies, (?:incubate (?:[0-9]+|X, where X is its power)|create a [A-Z][A-Za-z ]+? Role token attached to up to one target creature you control)\.$",
        RegexOptions.CultureInvariant)]
    private static partial Regex Line();

    internal override DepartureFirings? Match(string face, string line) =>
        line.StartsWith("When ", StringComparison.Ordinal)
        && Line().Match(LineText.Bare(line)) is { Success: true } match
        && DepartureText.NamesSelf(face, match.Groups["self"].Value)
            ? DepartureFirings.Dies : null;
}
