using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Combat;

namespace Majik.Core.Definitions;

public abstract partial record QuantityDef
{
    /// <summary>CR 508.4, 608.2h: count current attackers other than the creature named by this firing.</summary>
    internal sealed record OtherAttackingCreaturesSharingType : QuantityDef
    {
        internal const string Noun = "other attacking creature that shares a creature type with it";

        internal override TriggerOffer EventAmountOffer => TriggerOffer.Object | TriggerOffer.Attack;

        internal override int Evaluate(EffectContext context) =>
            context.Resolution.TriggeringObject?.OnTheBattlefield is { } recipient
                ? CombatStatus.Of(recipient)?.CountOtherAttackersSharingType(recipient) ?? 0
                : 0;

        internal override string SourceIn(DefinitionSourceWriter writer) =>
            "new QuantityDef.OtherAttackingCreaturesSharingType()";
    }
}
