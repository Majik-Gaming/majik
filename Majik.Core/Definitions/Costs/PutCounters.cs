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

        internal bool Blights => Recipient == CounterRecipient.ControlledCreature && Counter == CounterType.MinusOneMinusOne
            && PrintedReference.Length == 0 && Count > 0;

        internal static PutCounters Blight(int count) => new(CounterType.MinusOneMinusOne, count, CounterRecipient.ControlledCreature, "");

        internal override string? RequiredCastWords() => Blights ? $"blight {CardText.DefinitionLiterals.Number(Count)}"
            : Count == 1 && Recipient == CounterRecipient.ControlledCreature && Counter == CounterType.MinusOneMinusOne
                ? $"put a -1/-1 counter on {PrintedReference}" : null;

        internal override IAdditionalCost AsAdditionalCost() =>
            Blights ? MinusCounterOnCreatureAdditionalCost.Blight(Count)
            : RequiredCastWords() is { } words ? new MinusCounterOnCreatureAdditionalCost(Count, words) : base.AsAdditionalCost();

        internal override (bool Supported, ValueObjects.ManaCost? Mana) ResolutionPrice() => (Blights, null);

        internal override ICost Bind(CostContext context) => Recipient switch
        {
            CounterRecipient.Source => new AddCounterCost(context.Permanent, Counter, Count),
            CounterRecipient.ControlledCreature when Blights => MinusCounterOnCreatureAdditionalCost.Blight(Count),
            _ => throw new NotSupportedException($"Cannot put counters on {Recipient} as a cost."),
        };
    }
}
