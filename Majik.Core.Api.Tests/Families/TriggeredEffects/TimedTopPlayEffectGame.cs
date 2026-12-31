using System.Runtime.CompilerServices;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class TimedTopPlayEffectGame : TriggeredEffectGame
{
    private const string CounterThenExile = "put a +1/+1 counter on ~ and ";
    private readonly ConditionalWeakTable<TestGame, Action<int, Permanent?>> _before = new();

    internal override string Id => "exile-top-choose-play";
    internal override (string Trigger, string Effect) Example => ("When ~ enters", TimedTopPlayInstructionGame.Example);

    internal static bool PlaysLine(CardEntity card, PrintedLine line) =>
        !FamilyCards.HandWritten(card.Name)
        || !line.RecordText.Contains("exile the top ", StringComparison.Ordinal)
        || !line.RecordText.Contains(" may play ", StringComparison.Ordinal);

    internal static bool HasLeadingCounter(string effect) => effect.StartsWith(CounterThenExile, StringComparison.Ordinal)
        && TimedTopPlayObserver.Reads(effect[CounterThenExile.Length..]);

    internal override TriggeredWords? Read(string trigger, string effect) =>
        TimedTopPlayObserver.Reads(effect) || HasLeadingCounter(effect)
            ? new(trigger, "~", 0, 0, [], null, 0, [])
            {
                Own = this, OwnWords = effect, Optional = effect.StartsWith("you may ", StringComparison.Ordinal),
            }
            : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source)
    {
        LookAndTakeEffectGame.Stock(game, you, ["Forest", "Memnite"]);
        var effect = words.OwnWords!;
        var addsCounter = HasLeadingCounter(effect);
        var exile = addsCounter ? effect[CounterThenExile.Length..] : effect;
        var observer = new TimedTopPlayObserver(game, you, exile);
        observer.Queue();
        var checkExile = observer.Watch();
        if (!addsCounter)
        {
            _before.AddOrUpdate(game, (firings, _) => checkExile(firings));
            return;
        }

        // CR 400.7, 608.2c: a departed source gets no counter, even though the next instruction still exiles.
        var counters = game.Record<CounterAddedEvent>();
        _before.AddOrUpdate(game, (firings, permanent) =>
        {
            var additions = counters.Where(e => e.CounterType == CounterType.PlusOnePlusOne).ToArray();
            Assert.Equal(permanent is null ? 0 : firings, additions.Length);
            Assert.All(additions, added =>
            {
                Assert.Same(permanent, added.Target);
                Assert.Equal(words.Doubler == you ? 2 : 1, added.Amount);
            });
            checkExile(firings);
        });
    }

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        _before.GetValue(game, _ => throw new InvalidOperationException("Timed exile was not arranged."))(firings, named.SingleOrDefault());
        SameSeats(was, now);
    }
}
