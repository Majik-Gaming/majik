using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>The mana value of the permanent named by this firing, as the instruction resolves, or as it last existed
    /// on the battlefield (CR 202.3, 608.2h): 0 face down (CR 708.2a), the copied cost of a copy, the front face's cost of
    /// a transformed permanent (CR 202.3b), X as 0 (CR 202.3e).</summary>
    internal sealed record TriggeringPermanentManaValue : QuantityDef
    {
        internal override TriggerOffer ObjectAmountOffer => TriggerOffer.WatchedEntryOrAttack;

        internal override int Evaluate(EffectContext context)
        {
            if (context.Resolution.TriggeringObject is not { } entered) return 0;
            return CurrentCharacteristics.ManaValue(entered.Card, entered.Object);
        }

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            "new QuantityDef.TriggeringPermanentManaValue()";
    }
}
