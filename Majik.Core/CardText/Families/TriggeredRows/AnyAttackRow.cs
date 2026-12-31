using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Whenever one or more [creatures] attack", including goaded attackers (CR 508.1, 508.3): any player's declaration, once.</summary>
internal sealed class AnyAttackRow : TriggerEventRow
{
    internal override string Id => "any-attack";

    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.Source | TriggerOffer.SourcePermanent | TriggerOffer.Once
        | TriggerOffer.NewToken | TriggerOffer.AttackDeclaration;

    internal override bool Matches(TriggerDef trigger) =>
        trigger is TriggerDef.PlayerAttacks { ByAnyPlayer: true, ByOpponent: false, AgainstEnchantedPlayer: false };
}
