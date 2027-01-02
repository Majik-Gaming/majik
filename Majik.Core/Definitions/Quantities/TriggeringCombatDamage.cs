using Majik.Core.CardText;
using Majik.Core.CardText.Families;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>The amount of combat damage actually dealt in this firing's event (CR 120.4, 510.2, 615.6).</summary>
    internal sealed record TriggeringCombatDamage : QuantityDef
    {
        internal override string SourceCountWords => "the amount of damage this creature dealt to that player";

        internal override string SacrificeCountWords => "that many";

        internal override TriggerOffer EventAmountOffer => TriggerOffer.CombatDamageAmount;

        internal override int Evaluate(EffectContext context) => context.Resolution.TriggeringAmount ?? 0;

        internal override int? ForecastFromFiring(Abilities.TriggeredAbility firing) => firing.TriggeringAmount;

        internal override string SourceIn(DefinitionSourceWriter writer) => "new QuantityDef.TriggeringCombatDamage()";
    }
}
