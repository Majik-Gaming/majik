using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The number, name and entry status expected from the printed instruction.</summary>
internal sealed partial record PredefinedTokenWords(string Name, int Count, bool Tapped = false, bool Investigate = false)
{
    [GeneratedRegex(@"^(?:you )?create (?<n>a|an|two|three|four|five|six|seven|eight|nine|ten) (?<tapped>tapped )?(?<kind>[a-z]+) tokens?$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Creation();

    private static readonly string[] Numbers = ["an", "a", "two", "three", "four", "five", "six", "seven", "eight", "nine", "ten"];

    internal static PredefinedTokenWords? Read(string words)
    {
        var investigations = words.ToLowerInvariant() switch
        {
            "investigate" => 1,
            "investigate twice" => 2,
            "investigate three times" => 3,
            _ => 0,
        };
        if (investigations > 0) return new("Clue Token", investigations, Investigate: true);
        var match = Creation().Match(words);
        if (!match.Success) return null;
        var kind = match.Groups["kind"].Value.ToLowerInvariant();
        if (kind is not ("blood" or "clue" or "food" or "gold" or "junk" or "map" or "powerstone" or "treasure"
            or "lander" or "mutagen" or "vibranium" or "heartwood" or "walker" or "shard" or "incubator")) return null;
        var name = char.ToUpperInvariant(kind[0]) + kind[1..] + " Token";
        return new(name, Math.Max(1, Array.IndexOf(Numbers, match.Groups["n"].Value.ToLowerInvariant())),
            match.Groups["tapped"].Success);
    }

    internal IEnumerable<Permanent> Tokens(Player player) => player.Zones.Battlefield.CardsView
        .OfType<Permanent>().Where(card => card.IsToken && card.Name == Name);

    internal Action<int> Watch(TestGame game, Player you, int tokenMultiplier = 1)
    {
        var before = game.Players.SelectMany(Tokens).ToHashSet();
        var actions = Investigate ? game.Record<KeywordActionEvent>() : null;
        return times =>
        {
            foreach (var player in game.Players)
            {
                var created = Tokens(player).Where(token => !before.Contains(token)).ToArray();
                Assert.Equal(player == you ? times * Count * tokenMultiplier : 0, created.Length);
                Assert.All(created, token =>
                {
                    Assert.Same(you, token.Owner);
                    Assert.Equal(Tapped, token.IsTapped);
                });
            }

            if (actions is not null)
                Assert.Equal(times * Count, actions.Count(action => action.Action == KeywordActionFamilies.Investigate && action.Player == you));
        };
    }
}
