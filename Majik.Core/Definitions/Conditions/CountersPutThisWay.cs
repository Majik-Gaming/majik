using Majik.Core.Counters;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record ConditionDef
{
    /// <summary>CR 122.6, 608.2c, 614.6. The preceding instruction actually placed this many counters on creatures.</summary>
    public sealed record CountersPutThisWay(CounterType Kind, int Minimum) : ConditionDef
    {
        internal override ObjectFilter AsFilter() =>
            throw new NotSupportedException("This condition reads the result of a counter placement instruction.");

        internal override bool Holds(EffectContext context) => false;

        internal bool Follows(EffectDef? preceding) => preceding is EffectDef.PutCounters put && put.Counter == Kind;
    }
}
