using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

internal sealed class SourceCountersInstructionGame : TriggerInstructionGame
{
    internal override string Id => "source-counters";

    internal override string? Excludes(TriggerEventGame at, string head, string words) => at.CannotChangeSource;

    internal override IReadOnlyList<string> Words => ["put a +1/+1 counter on this creature"];

    internal override Action<int> Watch(TestGame game, Player you, Permanent source, string words)
    {
        return times => Assert.Equal(times, source.Counters.Count(Majik.Core.Counters.CounterType.PlusOnePlusOne));
    }
}
