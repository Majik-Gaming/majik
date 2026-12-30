using System.Text.RegularExpressions;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>Self-death lines that make Goblins or deal damage to a player or planeswalker are counted once on
/// destruction or sacrifice, and never on exile (CR 603.6c, 603.10a, 700.4).</summary>
internal sealed partial class DeathTokensAndDamageCases : DepartureCase.LineRule
{
    [GeneratedRegex(@"^When (.+?) enters or dies, create (?:a|two) 1/1 red Goblin creature tokens?\.$", RegexOptions.CultureInvariant)]
    private static partial Regex Goblins();

    [GeneratedRegex(@"^When (.+?) dies, it deals (?:\d+ damage to target player or planeswalker|damage equal to its power to (?:any target|each opponent))\.$", RegexOptions.CultureInvariant)]
    private static partial Regex Damage();

    internal override DepartureFirings? Match(string face, string line)
    {
        var match = Goblins().Match(line);
        if (!match.Success) match = Damage().Match(line);
        return match.Success && DepartureText.NamesSelf(face, match.Groups[1].Value) ? DepartureFirings.Dies : null;
    }
}
