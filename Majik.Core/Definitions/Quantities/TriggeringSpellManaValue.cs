using Majik.Core.CardText;
using Majik.Core.CardText.Families;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>"That spell's mana value", of the spell a cast trigger names (CR 202.3e, 107.3a): the value it had as it
    /// was cast, each announced X counted, never the mana paid for it. It is kept with the firing, so it is known once the
    /// spell has left the stack (CR 608.2h).</summary>
    internal sealed record TriggeringSpellManaValue : QuantityDef
    {
        internal override TriggerOffer EventAmountOffer => TriggerOffer.SpellManaValueAmount;

        internal override int? ForecastFromFiring(Abilities.TriggeredAbility firing) => firing.TriggeringSpellManaValue;

        internal override bool ReadsFiringAmount => true;

        // A cast trigger's firing amount is the announced mana value (TriggeredAbility.TriggeringSpellManaValue).
        internal override int Evaluate(EffectContext context) => context.Resolution.TriggeringAmount ?? 0;

        internal override string SourceIn(DefinitionSourceWriter writer) => "new QuantityDef.TriggeringSpellManaValue()";
    }
}
