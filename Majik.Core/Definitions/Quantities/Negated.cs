using Majik.Core.CardText.Families;
using Majik.Core.CardText;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>"-X": the number below it, negated.</summary>
    public sealed record Negated(QuantityDef Inner) : QuantityDef
    {
        internal override bool ReadsTargetSlot => Inner.ReadsTargetSlot;

        internal override TriggerOffer EventAmountOffer => Inner.EventAmountOffer;
        internal override bool ReadsFiringAmount => Inner.ReadsFiringAmount;

        internal override int Evaluate(EffectContext context) => -Inner.Evaluate(context);

        internal override int? Printed => -Inner.Printed;
        internal override int? XMultiplier => Inner is X ? -1 : base.XMultiplier;

        internal override string? SourceIn(DefinitionSourceWriter writer) =>
            Inner.SourceIn(writer) is { } inner ? $"new QuantityDef.Negated({inner})" : null;
    }
}
