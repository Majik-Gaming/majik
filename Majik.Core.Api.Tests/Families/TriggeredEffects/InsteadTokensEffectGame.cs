using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"create a [token]. If you control [N] or more lands, create a token that's a copy of ~ instead." (CR 608.2c,
/// 608.2h, 707.2): one token for each firing, a copy where the controller has the lands and the printed token where they
/// do not.</summary>
internal sealed partial class InsteadTokensEffectGame : TriggeredEffectGame
{
    [GeneratedRegex(@"^create a (?<p>\d)/(?<t>\d) green (?<kind>\w+) creature token\. If you control (?<n>\w+) or more lands, "
        + @"create a token that's a copy of ~ instead$")]
    private static partial Regex Words();

    // The tokens there before the ability resolves: the source of a copy is one itself.
    private static readonly ConditionalWeakTable<TestGame, HashSet<Permanent>> Before = [];

    internal override string Id => "instead-tokens";

    internal override (string Trigger, string Effect) Example => ("Whenever a land you control enters",
        "create a 1/1 green Insect creature token. If you control six or more lands, create a token that's a copy of ~ instead");

    internal override TriggeredWords? Read(string trigger, string effect) => Words().IsMatch(effect)
        ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect }
        : null;

    internal override void Prepare(TestGame game, TriggeredWords words, IReadOnlyCollection<Permanent> named) =>
        Before.AddOrUpdate(game, [.. Tokens(game)]);

    private static IEnumerable<Permanent> Tokens(TestGame game) =>
        game.Players.SelectMany(seat => seat.Zones.Battlefield.GetCards().OfType<Permanent>()).Where(token => token.IsToken);

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named, Snapshot was,
        Snapshot now, int firings)
    {
        SameSeats(was, now);
        var match = Words().Match(words.OwnWords!);
        var needed = new[] { "one", "two", "three", "four", "five", "six", "seven" }.ToList()
            .IndexOf(match.Groups["n"].Value) + 1;
        Assert.True(needed > 0, words.OwnWords);
        var lands = you.Zones.Battlefield.GetCards().Count(card => card.HasType(CardType.Land));
        var before = Before.TryGetValue(game, out var there) ? there : [];
        var made = Tokens(game).Where(token => !before.Contains(token)).ToList();
        Assert.Equal(firings * (words.Doubler == you ? 2 : 1), made.Count);
        Assert.All(made, token =>
        {
            Assert.Same(you, token.Controller);
            if (lands >= needed) Assert.DoesNotContain("Token", token.Name, StringComparison.Ordinal);
            else
            {
                Assert.Equal(match.Groups["kind"].Value + " Token", token.Name);
                Assert.Equal([ManaColor.Green], token.GetEffectiveColors());
                Assert.Equal(match.Groups["kind"].Value, Assert.Single(token.Subtypes).ToString());
                // CR 614.12: an opponent's Thalia, Heretic Cathar has your creatures enter tapped.
                Assert.Equal(game.Players.Any(seat => seat != you
                    && seat.Zones.Battlefield.GetCards().Any(card => card.Name == "Thalia, Heretic Cathar")), token.IsTapped);
                Assert.Empty(token.Abilities);
                Assert.Equal([CardType.Creature], token.CardTypes);
                var body = Assert.IsAssignableFrom<Creature>(token);
                Assert.Equal((int.Parse(match.Groups["p"].Value, System.Globalization.CultureInfo.InvariantCulture),
                    int.Parse(match.Groups["t"].Value, System.Globalization.CultureInfo.InvariantCulture)), (body.Power, body.Toughness));
            }
        });
    }
}
