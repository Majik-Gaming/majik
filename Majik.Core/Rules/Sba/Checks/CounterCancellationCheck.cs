using Majik.Core.Counters;
using Majik.Core.Zones;

namespace Majik.Core.Rules.Sba.Checks;

/// <summary>CR 704.5q — pairs of +1/+1 and -1/-1 counters cancel.</summary>
public sealed class CounterCancellationCheck : IStateBasedActionCheck
{
    public string Name => "CounterCancellation";

    public void Find(SbaContext ctx)
    {
        foreach (var perm in ctx.Permanents)
        {
            if (perm.Zone != ZoneType.Battlefield) continue;
            var plus = perm.Counters.Count(CounterType.PlusOnePlusOne);
            var minus = perm.Counters.Count(CounterType.MinusOneMinusOne);
            if (plus > 0 && minus > 0) ctx.Add(new CancelCounters(new(perm), plus, minus));
        }
    }
}
