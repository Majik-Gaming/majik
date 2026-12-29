using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Whenever this creature attacks" (CR 508.3a): its own declaration as an attacker, also only the first of the
/// turn. A qualification of the attack ("while ...") is another event.</summary>
internal sealed class SelfAttackRow : TriggerEventRow
{
    internal override string Id => "self-attack";

    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.NewToken | TriggerOffer.Source | TriggerOffer.SourcePermanent
        | TriggerOffer.DefendingPlayer | TriggerOffer.Attack | TriggerOffer.Once;

    internal override bool Matches(TriggerDef trigger) => trigger is TriggerDef.AttacksSelf { While: null }
        or TriggerDef.FirstAttacksSelf;
}
