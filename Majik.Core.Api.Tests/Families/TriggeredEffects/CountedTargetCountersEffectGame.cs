using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class CountedTargetCountersEffectGame : TriggeredEffectGame
{
    internal const string Attacked = "put a +1/+1 counter on each of up to X target creatures you control, where X is the number of opponents you attacked this turn";

    internal override string Id => "counted-target-counters";

    internal override (string Trigger, string Effect) Example => ("Whenever you attack", Attacked);

    // One is a legal choice on the whole-card game's declaration against one player.
    internal override TriggeredWords? Read(string trigger, string effect) =>
        effect == Attacked ? new(trigger, "target creature you control", 0, 0, [], null, 0, []) { Own = this } : null;

    internal override bool Aims => true;

    internal override void Check(TestGame game, Player you, TriggeredWords words, IReadOnlyCollection<Permanent> named,
        Snapshot was, Snapshot now, int firings)
    {
        SameSeats(was, now);
        var target = Assert.Single(named);
        Assert.Equal(firings * (words.Doubler == you ? 2 : 1), target.Counters.Count(CounterType.PlusOnePlusOne));
    }
}
