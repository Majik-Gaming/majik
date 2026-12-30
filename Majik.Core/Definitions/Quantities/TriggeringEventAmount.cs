using Majik.Core.CardText;
using Majik.Core.CardText.Families;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>The actual number captured for this firing (CR 119.9, 603.2c, 608.2h, 614.6, 701.9a).
    /// Each instruction binds to the kind of event that supplied its number.</summary>
    internal sealed record TriggeringEventAmount(TriggerAmountKind Kind) : QuantityDef
    {
        public TriggerAmountKind Kind { get; } = CanRead(Kind) ? Kind
            : throw new ArgumentOutOfRangeException(nameof(Kind));

        internal static bool CanRead(TriggerAmountKind kind) => kind is TriggerAmountKind.Discard or TriggerAmountKind.LifeGain;

        internal override TriggerOffer EventAmountOffer => Kind == TriggerAmountKind.Discard
            ? TriggerOffer.DiscardAmount : TriggerOffer.LifeGainAmount;

        internal override int Evaluate(EffectContext context) => context.Resolution.TriggeringAmount ?? 0;

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            writer.Using("Majik.Core.CardText.Families", $"new QuantityDef.TriggeringEventAmount(TriggerAmountKind.{Kind})");
    }
}
