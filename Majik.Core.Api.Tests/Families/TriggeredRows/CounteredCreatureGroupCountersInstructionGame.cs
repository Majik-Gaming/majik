using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.Core.Services;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class CounteredCreatureGroupCountersInstructionGame : TriggerInstructionGame
{
    internal override string? ExcludedByEvent(TriggerEventGame at, string head, string words) =>
        at is SelfCastEventGame ? base.ExcludedByEvent(at, head, words) : null;

    internal override string Id => CounteredCreatureGroupCountersRow.Name;
    internal override IReadOnlyList<string> Words =>
        ["put a +1/+1 counter on each other creature you control with a +1/+1 counter on it"];

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var ours = TriggerEventGame.Creature(game, you);
        var unmarked = TriggerEventGame.Creature(game, you);
        var theirs = TriggerEventGame.Creature(game, Opponents(game, you)[0]);
        CountersService.Add(ours, CounterType.PlusOnePlusOne);
        CountersService.Add(theirs, CounterType.PlusOnePlusOne);
        return firings =>
        {
            Assert.Equal(1 + firings, ours.Counters.Count(CounterType.PlusOnePlusOne));
            Assert.Equal(0, unmarked.Counters.Count(CounterType.PlusOnePlusOne));
            Assert.Equal(1, theirs.Counters.Count(CounterType.PlusOnePlusOne));
        };
    }
}
