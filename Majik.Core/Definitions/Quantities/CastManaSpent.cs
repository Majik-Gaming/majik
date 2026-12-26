using Majik.Core.CardText;
using Majik.Core.Mana;
using Majik.Core.ValueObjects;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>Measures of the source spell's payment (CR 106.1, 601.2h). A stack copy has its own empty receipt
    /// (CR 707.10), even though its resolution may still name the original card.</summary>
    internal abstract record CastManaSpent : QuantityDef
    {
        internal sealed override int Evaluate(EffectContext context) => Measure(
            context.Resolution.ResolvingSpellCopy?.ManaSpent
            ?? (context.SourceCard is null ? ManaSpent.None : context.SourceView.Cast.ManaSpent));

        internal abstract int Measure(ManaSpent spent);

        internal sealed record Colors : CastManaSpent
        {
            internal override int Measure(ManaSpent spent) => spent.IsEmpty ? 0 : spent.DistinctColors.Count;
            internal override string SourceIn(DefinitionSourceWriter writer) => "new QuantityDef.CastManaSpent.Colors()";
        }

        internal sealed record Total : CastManaSpent
        {
            internal override int Measure(ManaSpent spent) => spent.Total;
            internal override string SourceIn(DefinitionSourceWriter writer) => "new QuantityDef.CastManaSpent.Total()";
        }

        internal sealed record OfColor(ManaColor Color) : CastManaSpent
        {
            internal override int Measure(ManaSpent spent) => spent.OfColor(Color);
            internal override string SourceIn(DefinitionSourceWriter writer) =>
                $"new QuantityDef.CastManaSpent.OfColor(ManaColor.{Color})";
        }
    }
}
