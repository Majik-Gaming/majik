using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class RevealTopCountersEffectGame : TriggeredEffectGame
{
    private static readonly string DrawFirst =
        RevealTopCountersInAGameTests.DrawFirst.Replace("this creature", "~", StringComparison.Ordinal);
    private static readonly string CountersFirst =
        RevealTopCountersInAGameTests.CountersFirst.Replace("this creature", "~", StringComparison.Ordinal);

    internal override string Id => "reveal-top-counters";

    internal override (string Trigger, string Effect) Example => ("When ~ enters", CountersFirst);

    internal override TriggeredWords? Read(string trigger, string effect) => effect == DrawFirst || effect == CountersFirst
        ? new(trigger, "~", 0, 0, [], CounterType.PlusOnePlusOne, 0, []) { Own = this }
        : null;

    internal override void Arrange(TestGame game, Player you, TriggeredWords words, Func<Permanent?> source) =>
        RevealTopCountersInstructionGame.Stock(game);

    internal override void Check(TestGame game, Player you, TriggeredWords words,
        IReadOnlyCollection<Permanent> named, Snapshot was, Snapshot now, int firings)
    {
        for (var seat = 0; seat < was.Seats.Count; seat++)
        {
            Assert.Equal(was[seat].Library - firings, now[seat].Library);
            Assert.Equal(was[seat].Life, now[seat].Life);
            Assert.Equal(was[seat].Hand.Concat(Enumerable.Range(0, firings)
                .Select(i => i % 2 == 0 ? "Grizzly Bears" : "Wastes")), now[seat].Hand);
        }

        foreach (var source in named)
        {
            var multiplier = source.Controller == words.Doubler ? 2 : 1;
            Assert.Equal((firings + 1) / 2 * was.Seats.Count * multiplier,
                source.Counters.Count(CounterType.PlusOnePlusOne));
        }
    }
}

