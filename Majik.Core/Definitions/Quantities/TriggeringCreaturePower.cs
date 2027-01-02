using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>The power of the creature named by this firing, as the instruction resolves (CR 208.3, 608.2h).</summary>
    internal sealed record TriggeringCreaturePower(bool SaysIts = false) : QuantityDef
    {
        internal override TriggerOffer ObjectAmountOffer => TriggerOffer.BattlefieldCreature;
        internal override string? PrintedObjectAmount => SaysIts ? ObjectAmountWords.ItsPower : null;

        internal override int? ForecastFromFiring(Abilities.TriggeredAbility firing) => firing.TriggeringObject?.BattlefieldBody.Power;
        internal override int ForecastFromDeparture(Permanent leaving) => leaving.GetEffectivePower();

        internal override int Evaluate(EffectContext context) =>
            context.Resolution.TriggeringObject is { } creature ? ObjectViews.EntrantBodyOf(creature).Power ?? 0 : 0;

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            SaysIts ? "new QuantityDef.TriggeringCreaturePower(SaysIts: true)" : "new QuantityDef.TriggeringCreaturePower()";
    }
}
