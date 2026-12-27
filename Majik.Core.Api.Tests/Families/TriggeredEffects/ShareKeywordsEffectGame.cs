using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed partial class ShareKeywordsEffectGame : TriggeredEffectGame
{
    private static readonly ConditionalWeakTable<TestGame, Dictionary<Permanent, IReadOnlySet<string>>> Seen = [];

    [GeneratedRegex(@"^(?<who>creatures you control|~|it) gains? (?<first>.+?) until end of turn if [^.]+\. The same is true for (?<rest>.+)$")]
    private static partial Regex Printed();

    [GeneratedRegex(", and |, | and ")]
    private static partial Regex ListSeparator();

    internal override string Id => "share-keywords";
    internal override (string Trigger, string Effect) Example => (EachStepEventGame.Combat,
        "creatures you control gain flying until end of turn if a creature you control has flying. The same is true for trample");

    internal override TriggeredWords? Read(string trigger, string effect)
    {
        var match = Printed().Match(effect);
        if (!match.Success) return null;
        var keywords = ListSeparator().Split(match.Groups["rest"].Value).Prepend(match.Groups["first"].Value)
            .Select(keyword => keyword switch
            {
                "landwalk" => "Islandwalk",
                "protection" => "protection from red",
                _ => KeywordNames.TryCanonical(keyword, out var canonical) ? canonical : keyword,
            }).ToArray();
        return new(trigger, match.Groups["who"].Value, 0, 0, keywords, null, 0, []) { Own = this };
    }

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        foreach (var keyword in words.Keywords)
        {
            var donor = TriggerEventGame.Creature(game, you);
            EffectDef.GrantKeywords.GrantTo(donor, keyword);
        }
    }

    internal override void Observe(TestGame game) =>
        Seen.AddOrUpdate(game, game.Players.SelectMany(seat => seat.Zones.Battlefield.GetCards()).OfType<Permanent>()
            .ToDictionary(permanent => permanent, permanent =>
            {
                var keywords = new HashSet<string>(game.Services.Effects.EffectiveKeywords(permanent), StringComparer.OrdinalIgnoreCase);
                if (Protection.IndividualQualities(permanent).Any(pair => pair.Text == "red")) keywords.Add("protection from red");
                return (IReadOnlySet<string>)keywords;
            }));

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        var seen = Seen.GetValue(game, _ => throw new InvalidOperationException("The game must capture the resolved board."));
        if (firings > 0)
            foreach (var recipient in named)
                Assert.All(words.Keywords, keyword => Assert.Contains(keyword, seen[recipient]));
    }
}
