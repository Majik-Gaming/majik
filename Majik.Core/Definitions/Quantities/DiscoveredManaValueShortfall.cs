using Majik.Core.CardText;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>CR 400.7h, 608.2h, 701.57c. How much the discovered card's mana value
    /// falls below a stated bound. No discovered card or no shortfall gives zero.</summary>
    internal sealed record DiscoveredManaValueShortfall : QuantityDef
    {
        public DiscoveredManaValueShortfall(int bound)
        {
            ArgumentOutOfRangeException.ThrowIfNegative(bound);
            Bound = bound;
        }

        internal int Bound { get; }

        internal override int Evaluate(EffectContext context) =>
            context.DiscoveredManaValue is { } value
                ? Math.Max(0, Bound - value) : 0;

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            $"new QuantityDef.DiscoveredManaValueShortfall({DefinitionLiterals.Number(Bound)})";
    }
}
