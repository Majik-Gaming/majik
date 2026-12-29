using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class ControlledCreatureGroupCountersInstructionGame : TriggerInstructionGame
{
    internal const string Placement = "put a +1/+1 counter on each creature you control";

    internal override string Id => "controlled-creature-group-counters";

    internal override IReadOnlyList<string> Words => [Placement];

    internal override string? Excludes(TriggerEventGame at, string head, string words) =>
        at is WatchedEntryEventGame && head.StartsWith("Whenever this creature or another ", StringComparison.Ordinal)
        || at is YourCastEventGame && CastAtTargetGame.IsTargetingHead(head)
            ? null : "The effect's games play a qualifying entry or a targeted cast.";

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        var yours = TriggerEventGame.Creature(game, you);
        var theirs = TriggerEventGame.Creature(game, Opponents(game, you)[0]);
        return firings =>
        {
            Assert.Equal(firings, yours.Counters.Count(CounterType.PlusOnePlusOne));
            Assert.Equal(0, theirs.Counters.Count(CounterType.PlusOnePlusOne));
        };
    }
}
