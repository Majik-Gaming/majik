using Majik.Core.Costs;
using Majik.Core.Counters;

namespace Majik.Core.Definitions;

/// <summary>Which permanent receives counters as payment (CR 118.3, 602.2b). No target is declared.</summary>
public enum CounterRecipient
{
    Source,
    ControlledCreature,
}

public abstract partial record CostDef
{
    /// <summary>CR 601.2h, 602.2b. Place the counters once, as part of the locked cost.</summary>
    public sealed record PutCounters(CounterType Counter, int Count, CounterRecipient Recipient, string PrintedReference) : CostDef
    {
        public static PutCounters OnControlledCreature(CounterType counter, int count) =>
            new(counter, count, CounterRecipient.ControlledCreature, "a creature you control");

        internal override string? RequiredCastWords() =>
            Count == 1 && Recipient == CounterRecipient.ControlledCreature && Counter == CounterType.MinusOneMinusOne
                ? $"put a -1/-1 counter on {PrintedReference}" : null;

        internal override IAdditionalCost AsAdditionalCost() =>
            Count == 1 && Recipient == CounterRecipient.ControlledCreature && Counter == CounterType.MinusOneMinusOne
                ? new MinusCounterOnCreatureAdditionalCost() : base.AsAdditionalCost();

        internal override ICost Bind(CostContext context) => Recipient switch
        {
            CounterRecipient.Source => new AddCounterCost(context.Permanent, Counter, Count),
            _ => throw new NotSupportedException($"Cannot put counters on {Recipient} as a cost."),
        };
    }
}
