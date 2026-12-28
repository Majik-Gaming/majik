using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families;

internal static partial class TriggeredLineGames
{
    // CR 611.3a, 613.1f. A counter can switch on another printed line's static keyword grant.
    // Read the narrow printed form independently of the selector or layer that the engine installed.
    private static ILookup<Player, string> CounterGrants(TestGame game, IEnumerable<Permanent> battlefield, CounterType placed) =>
        ReadGrants(game, battlefield, placed).ToLookup(grant => grant.Controller, grant => grant.Keyword);

    private static IEnumerable<(Player Controller, string Keyword)> ReadGrants(
        TestGame game, IEnumerable<Permanent> battlefield, CounterType placed)
    {
        const string group = "Creatures you control with ";
        const string grant = "counters on them have ";
        foreach (var source in battlefield)
        {
            if (source.IsFaceDown || source.Controller is not { } controller
                || game.Services.Cards?.GetByName(source.GetEffectiveName())?.OracleText is not { } text) continue;
            foreach (var line in text.Split('\n'))
            {
                if (!line.StartsWith(group, StringComparison.Ordinal) || !line.EndsWith('.')) continue;
                var rest = line[group.Length..];
                var counter = rest.IndexOf(grant, StringComparison.Ordinal);
                if (counter < 0 || counter != 0 && rest[..counter] != placed.Name + " ") continue;
                var keyword = rest[(counter + grant.Length)..^1];
                if (KeywordNames.TryCanonical(keyword, out var canonical))
                    yield return (controller, canonical);
            }
        }
    }
}
