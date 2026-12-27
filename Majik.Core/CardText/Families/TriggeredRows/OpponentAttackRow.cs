using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Once for an opponent's declaration, with its full cohort (CR 508.3–4).</summary>
internal sealed class OpponentAttackRow : TriggerEventRow
{
    internal override string Id => "opponent-attack";

    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.Source | TriggerOffer.SourcePermanent
        | TriggerOffer.Once | TriggerOffer.NewToken | TriggerOffer.Player | TriggerOffer.AttackDeclaration;

    internal override bool Matches(TriggerDef trigger) =>
        trigger is TriggerDef.PlayerAttacks { ByOpponent: true, AgainstEnchantedPlayer: false };
}
