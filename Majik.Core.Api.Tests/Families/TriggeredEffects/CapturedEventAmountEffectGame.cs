using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Compare the changes from a known gain or discard batch with the words of the counter or token instruction
/// (CR 119.9, 603.2c, 608.2h, 701.7, 701.9).</summary>
internal sealed class CapturedEventAmountEffectGame : TriggeredEffectGame
{
    private const string Create = "create that many ";
    private const string Tapped = "tapped ";

    internal override string Id => "captured-event-amount";
    internal override (string Trigger, string Effect) Example =>
        (PlayerDiscardsEventGame.YouDiscard, "create that many tapped 2/2 black Zombie creature tokens");

    internal override TriggeredWords? Read(string trigger, string effect)
    {
        var count = trigger switch
        {
            PlayerDiscardsEventGame.YouDiscard or PlayerDiscardsEventGame.OpponentDiscards
                or PlayerDiscardsEventGame.AnyoneDiscards => PlayerDiscardsEventGame.BatchSize,
            LifeGainEventGame.Head or LifeGainEventGame.OpponentHead => LifeGainEventGame.GainSize,
            _ => 0,
        };
        if (count == 0) return null;
        var tapped = effect.StartsWith(Create + Tapped, StringComparison.Ordinal);
        var token = effect.StartsWith(Create, StringComparison.Ordinal)
            ? TriggeredCreatureToken.Read("create two " + effect[(Create.Length + (tapped ? Tapped.Length : 0))..])
            : null;
        if (token is null && effect is not ("put that many +1/+1 counters on ~" or CapturedEventAmountInAGameTests.Counters))
            return null;
        return new(trigger, "~", 0, 0, [], null, 0, [])
        {
            Own = this,
            CapturedAmount = new(count, token, tapped),
        };
    }

    internal override void Prepare(TestGame game, TriggeredWords words, IReadOnlyCollection<Permanent> named)
    {
        var evidence = words.CapturedAmount!;
        evidence.TokenBefore = Tokens(game).ToHashSet();
        evidence.CountersBefore = named.ToDictionary(source => source, source => source.Counters.Count(CounterType.PlusOnePlusOne));
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        var evidence = words.CapturedAmount!;
        var count = evidence.Count * firings * (words.Doubler == you ? 2 : 1);
        if (evidence.Token is { } token)
        {
            var made = Tokens(game).Where(entrant => !evidence.TokenBefore.Contains(entrant)).ToArray();
            token.Compare(you, made, count);
            Assert.All(made, entrant => Assert.Equal(evidence.Tapped, entrant.IsTapped));
        }
        else
            foreach (var source in named)
                Assert.Equal(count + evidence.CountersBefore[source], source.Counters.Count(CounterType.PlusOnePlusOne));
    }

    private static IEnumerable<Permanent> Tokens(TestGame game) =>
        game.Players.SelectMany(seat => seat.Zones.Battlefield.CardsView.OfType<Permanent>()).Where(card => card.IsToken);
}

internal sealed record CapturedAmountEvidence(int Count, TriggeredCreatureToken? Token, bool Tapped)
{
    internal HashSet<Permanent> TokenBefore { get; set; } = [];
    internal Dictionary<Permanent, int> CountersBefore { get; set; } = [];
}

internal sealed partial record TriggeredWords
{
    internal CapturedAmountEvidence? CapturedAmount { get; init; }
}
