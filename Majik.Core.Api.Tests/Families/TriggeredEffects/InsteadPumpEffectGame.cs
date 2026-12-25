using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"it gets +p/+t until end of turn. If you control [N] or more creatures, it gets +p/+t and gains [keyword] until
/// end of turn instead." (CR 608.2c, 608.2h): the source changes by one of the two, never by both.</summary>
internal sealed partial class InsteadPumpEffectGame : TriggeredEffectGame
{
    private static readonly ConditionalWeakTable<TestGame, Dictionary<Permanent, (int, int)>> Sizes = [];
    private static readonly ConditionalWeakTable<TestGame, Dictionary<Permanent, (int Power, int Toughness, bool Keyword)>> Seen = [];

    [GeneratedRegex(@"^it gets \+(?<p>\d)/\+(?<t>\d) until end of turn\. If you control (?<n>\w+) or more creatures, "
        + @"it gets \+(?<p2>\d)/\+(?<t2>\d) and gains (?<kw>\w+) until end of turn instead$")]
    private static partial Regex Words();

    internal override string Id => "instead-pump";

    internal override (string Trigger, string Effect) Example => ("Whenever ~ attacks",
        "it gets +1/+1 until end of turn. If you control four or more creatures, it gets +2/+2 and gains indestructible "
        + "until end of turn instead");

    internal override TriggeredWords? Read(string trigger, string effect) => Words().IsMatch(effect)
        ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect }
        : null;

    internal override void Prepare(TestGame game, TriggeredWords words, IReadOnlyCollection<Permanent> named) =>
        Sizes.AddOrUpdate(game, named.ToDictionary(p => p, p => (p.GetEffectivePower(), p.GetEffectiveToughness())));

    internal override void Observe(TestGame game) => Seen.AddOrUpdate(game, game.Players
        .SelectMany(seat => seat.Zones.Battlefield.GetCards().OfType<Creature>()).ToDictionary(p => (Permanent)p, p =>
            (p.GetEffectivePower(), p.GetEffectiveToughness(), CombatAbilities.HasKeyword(p, "Indestructible"))));

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named, Snapshot was,
        Snapshot now, int firings)
    {
        SameSeats(was, now);
        var match = Words().Match(words.OwnWords!);
        var needed = new[] { "one", "two", "three", "four", "five", "six" }.ToList().IndexOf(match.Groups["n"].Value) + 1;
        Assert.True(needed > 0, words.OwnWords);
        var more = you.Zones.Battlefield.GetCards().OfType<Permanent>().Count(p => p.IsEffectivelyCreature()) >= needed;
        var power = int.Parse(match.Groups[more ? "p2" : "p"].Value, System.Globalization.CultureInfo.InvariantCulture);
        var toughness = int.Parse(match.Groups[more ? "t2" : "t"].Value, System.Globalization.CultureInfo.InvariantCulture);
        var keyword = char.ToUpperInvariant(match.Groups["kw"].Value[0]) + match.Groups["kw"].Value[1..];
        Assert.Equal("Indestructible", keyword);
        Assert.True(Seen.TryGetValue(game, out var seen) && Sizes.TryGetValue(game, out _));
        foreach (var source in named)
        {
            // A source that left has no size to judge.
            if (!seen!.TryGetValue(source, out var after)) continue;
            var (p, t) = Sizes.TryGetValue(game, out var sizes) && sizes.TryGetValue(source, out var size) ? size : default;
            Assert.Equal((p + firings * power, t + firings * toughness, more && firings > 0),
                (after.Power, after.Toughness, after.Keyword));
        }
    }
}
