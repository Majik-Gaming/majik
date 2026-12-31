using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Checks both what paying for a counter action costs and what the conditional instruction changes.</summary>
internal sealed partial class CounterPaymentEffectGame : TriggeredEffectGame
{
    private readonly ConditionalWeakTable<TestGame, IReadOnlyList<KeywordActionEvent>> _events = [];
    private readonly ConditionalWeakTable<Snapshot, EventCount> _positions = [];
    private readonly ConditionalWeakTable<Permanent, KeywordActionEvent> _affected = [];
    private sealed record EventCount(int Value);

    private const string Goblins = "create two 1/1 black and red Goblin creature tokens";
    private const string Treasure = "create a Treasure token";
    private const string Draw = "you draw a card and lose 1 life";
    private const string Discard = "each opponent discards a card";
    private const string Lose = "you lose 3 life";

    [GeneratedRegex(@"^you may (?<price>blight [0-9]+|pay (?:\{[^}]+\})+)\. If you (?<condition>do|don't), (?<reward>.+)$",
        RegexOptions.CultureInvariant)]
    private static partial Regex Words();

    internal override string Id => "counter-action-payment";
    internal override (string Trigger, string Effect) Example => ("When ~ enters", "you may blight 1. If you do, " + Treasure);

    internal override TriggeredWords? Read(string trigger, string effect)
    {
        var reading = Words().Match(effect);
        if (!reading.Success) return null;
        var price = reading.Groups["price"].Value;
        var reward = reading.Groups["reward"].Value;
        var positive = reading.Groups["condition"].Value == "do";
        var matched = price.StartsWith("blight ", StringComparison.Ordinal)
            ? positive && reward is Goblins or Treasure or Draw or Discard || !positive && reward == Lose
            : positive && FixedKeywordWords.Read(reward)?.Game is EndureKeywordGame
                || !positive && FixedKeywordWords.Read(reward)?.Game is BlightKeywordGame;
        return matched ? new(trigger, "~", 0, 0, [], null, 0, []) { Own = this, OwnWords = effect } : null;
    }

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        var reading = Words().Match(words.OwnWords!);
        var hasBlightPrice = reading.Groups["price"].Value.StartsWith("blight ", StringComparison.Ordinal);
        var reward = reading.Groups["reward"].Value;
        for (var i = 0; i < 4; i++)
        {
            game.Place(you, "Hill Giant");
            if (!hasBlightPrice) game.Place(you, "Plains");
            if (reward == Draw) game.Place(you, "Forest", ZoneType.Library);
            if (reward == Discard)
                foreach (var opponent in game.Players.Where(seat => seat != you))
                    game.Place(opponent, "Mountain", ZoneType.Hand);
        }
        var script = game.Script(you);
        var other = script.OtherDeclarativeYesNoAnswer;
        script.OtherDeclarativeYesNoAnswer = prompt =>
            prompt.Contains("white Spirit", StringComparison.Ordinal) ? true
            : prompt.Contains("blight ", StringComparison.OrdinalIgnoreCase) || prompt.Contains("endure", StringComparison.OrdinalIgnoreCase)
                ? reading.Groups["condition"].Value == "do" : other?.Invoke(prompt);
        var optional = script.OtherOptionalAnswer;
        script.OtherOptionalAnswer = prompt =>
            prompt.Contains("white Spirit", StringComparison.Ordinal) ? true : optional?.Invoke(prompt);
        _events.AddOrUpdate(game, game.Record<KeywordActionEvent>());
    }

    internal override bool ChangesUnnamed(Permanent permanent) => _affected.TryGetValue(permanent, out _)
        || permanent.Name == "Plains";

    internal override void Observe(TestGame game, Snapshot seats) =>
        _positions.Add(seats, new(_events.TryGetValue(game, out var events) ? events.Count : 0));

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        var reading = Words().Match(words.OwnWords!);
        var price = reading.Groups["price"].Value;
        var reward = reading.Groups["reward"].Value;
        var action = FixedKeywordWords.Read(reward);
        var blightPrice = price.StartsWith("blight ", StringComparison.Ordinal);
        var expectedAction = blightPrice ? "blight" : action!.Game.Id;
        var count = blightPrice ? int.Parse(price.AsSpan("blight ".Length), CultureInfo.InvariantCulture) : action!.Count;
        var start = _positions.GetValue(was, _ => new(0)).Value;
        var end = _positions.GetValue(now, _ => new(0)).Value;
        var events = _events.GetValue(game, _ => []).Skip(start).Take(end - start).ToArray();
        Assert.Equal(reward == Lose ? 0 : firings, events.Length);
        foreach (var acted in events)
        {
            Assert.Equal(expectedAction, acted.Action);
            Assert.Equal(count, acted.Amount);
            Assert.Same(you, acted.Player);
            var recipient = Assert.IsAssignableFrom<Permanent>(Assert.Single(acted.Objects));
            _affected.AddOrUpdate(recipient, acted);
        }

        var mine = game.Players.ToList().IndexOf(you);
        for (var seat = 0; seat < was.Seats.Count; seat++)
        {
            Assert.Equal(was[seat].Life - (seat == mine ? firings * (reward == Lose ? 3 : reward == Draw ? 1 : 0) : 0),
                now[seat].Life);
            Assert.Equal(was[seat].Hand.Count + (seat == mine ? (reward == Draw ? firings : 0)
                : reward == Discard ? -firings : 0), now[seat].Hand.Count);
            if (seat == mine && reward is Goblins or Treasure)
            {
                var token = reward == Goblins ? "Goblin Token" : "Treasure Token";
                Assert.Equal(was[seat].Battlefield.Count(card => card == token) + firings * (reward == Goblins ? 2 : 1),
                    now[seat].Battlefield.Count(card => card == token));
            }
        }
    }
}
