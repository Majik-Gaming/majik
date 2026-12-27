using System.Text.RegularExpressions;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Only the placement changes the source. The following token batch uses the marker count after that placement
/// and the departed object's count when no placement is possible (CR 608.2c, 608.2h, 614.16).</summary>
internal sealed partial class PlacedCounterTokensEffectGame : TriggeredEffectGame
{
    private const int StartingCounters = 1;

    internal override string Id => "placed-counter-tokens";

    internal override (string Trigger, string Effect) Example => ("At the beginning of your upkeep",
        "put a muster counter on ~. Then create a 1/1 red and white Soldier creature token with haste for each muster counter on ~");

    [GeneratedRegex(@"^put (?:a|an) (?<marker>[a-z]+) counter on ~\. Then (?<token>create .+) for each \k<marker> counter on (?:~|it)$")]
    private static partial Regex Wording();

    internal override TriggeredWords? Read(string trigger, string effect) =>
        Wording().Match(effect) is { Success: true } words && TriggeredCreatureToken.Read(words.Groups["token"].Value) is { } token
            ? new(trigger, "~", 0, 0, [], null, 0, [])
            {
                Own = this,
                PlacedCounterTokens = new(new CounterType(SliceInfo.Sentence(words.Groups["marker"].Value)), token),
            }
            : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        var evidence = words.PlacedCounterTokens!;
        evidence.Source = source() ?? throw new InvalidOperationException("The source must start on the battlefield.");
        evidence.Source.Counters.Add(evidence.Counter, StartingCounters);
    }

    internal override void Prepare(TestGame game, TriggeredWords words, IReadOnlyCollection<Permanent> named) =>
        words.PlacedCounterTokens!.Before = Tokens(game).ToHashSet();

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        var evidence = words.PlacedCounterTokens!;
        var source = evidence.Source!;
        var multiplier = words.Doubler == you ? 2 : 1;
        var placed = source.Zone == ZoneType.Battlefield ? multiplier : 0;
        var expected = Enumerable.Range(1, firings).Sum(i => (StartingCounters + i * placed) * multiplier);
        if (source.Zone == ZoneType.Battlefield)
            Assert.Equal(StartingCounters + firings * placed, source.Counters.Count(evidence.Counter));
        evidence.Token.Compare(you, Tokens(game).Where(token => !evidence.Before.Contains(token)), expected);
        SameSeats(was, now);
    }

    private static IEnumerable<Permanent> Tokens(TestGame game) =>
        game.Players.SelectMany(player => player.Zones.Battlefield.CardsView.OfType<Permanent>()).Where(card => card.IsToken);
}

internal sealed record PlacedCounterTokenEvidence(CounterType Counter, TriggeredCreatureToken Token)
{
    public Permanent? Source { get; set; }
    public HashSet<Permanent> Before { get; set; } = [];
}

internal sealed partial record TriggeredWords
{
    internal PlacedCounterTokenEvidence? PlacedCounterTokens { get; init; }
}
