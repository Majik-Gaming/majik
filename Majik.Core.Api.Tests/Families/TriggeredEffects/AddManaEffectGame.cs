using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Mana;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>"Add ...": the printed mana goes to the ability's controller alone, each time it resolves (CR 106.4).</summary>
internal sealed partial class AddManaEffectGame : TriggeredEffectGame
{
    private sealed class Seen
    {
        public Func<Permanent?> Source { get; set; } = () => null;
        public Guid From { get; set; }
        public Dictionary<Player, string> Most { get; } = [];
    }

    private static readonly ConditionalWeakTable<TestGame, Seen> Games = [];

    internal override string Id => "add-mana";
    internal override (string Trigger, string Effect) Example => ("Whenever ~ attacks", "add {R}{R}");

    [GeneratedRegex(@"^add (?:(?:\{[WUBRGC]\})+|one mana of any color|\{[WUBRG]\} or \{[WUBRG]\})$")]
    private static partial Regex Words();

    internal override TriggeredWords? Read(string trigger, string effect) => Words().IsMatch(effect)
        ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect }
        : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source) =>
        Games.GetOrCreateValue(game).Source = source;

    // The mana is gone as its step ends, so each look keeps the most a seat has held from the source. The games put
    // other mana in the pools to pay for what causes the trigger.
    internal override void Observe(TestGame game)
    {
        var seen = Games.GetOrCreateValue(game);
        if (seen.Source() is { } source) seen.From = source.InstanceId;
        foreach (var seat in game.Players)
        {
            var held = AddManaSpellGame.Letters(seat.ManaPool.Units
                .Where(unit => unit.Source.CardId == seen.From && unit.Lasts == ManaDuration.Step).Select(unit => unit.Color));
            if (held.Length > seen.Most.GetValueOrDefault(seat, "").Length) seen.Most[seat] = held;
        }
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        var seen = Games.GetOrCreateValue(game);
        var expected = string.Concat(string.Concat(Enumerable.Repeat(AddManaSpellGame.Printed(words.OwnWords!), firings)).Order());
        foreach (var seat in game.Players)
            Assert.Equal(seat == you ? expected : "", seen.Most.GetValueOrDefault(seat, ""));
    }
}
