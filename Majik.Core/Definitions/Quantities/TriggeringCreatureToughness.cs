using Majik.Core.Cards;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>The toughness of the creature named by this firing, as the instruction resolves (CR 208.3, 608.2h).</summary>
    internal sealed record TriggeringCreatureToughness(bool SaysIts = false) : QuantityDef
    {
        internal override TriggerOffer ObjectAmountOffer => TriggerOffer.BattlefieldCreature;
        internal override string? PrintedObjectAmount => SaysIts ? ObjectAmountWords.ItsToughness : null;

        internal override int? ForecastFromFiring(Abilities.TriggeredAbility firing) => firing.TriggeringObject?.BattlefieldBody.Toughness;
        internal override int ForecastFromDeparture(Permanent leaving) => leaving.GetEffectiveToughness();

        internal override int Evaluate(EffectContext context) =>
            context.Resolution.TriggeringObject is { } creature ? ObjectViews.EntrantBodyOf(creature).Toughness ?? 0 : 0;

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            SaysIts ? "new QuantityDef.TriggeringCreatureToughness(SaysIts: true)" : "new QuantityDef.TriggeringCreatureToughness()";
    }
}
