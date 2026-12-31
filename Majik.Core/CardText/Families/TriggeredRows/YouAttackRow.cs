using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"Whenever you attack" and "with one or more [creatures]" (CR 508.3): the declaration as a whole, so it names no
/// one creature and no one defending player.</summary>
internal sealed class YouAttackRow : TriggerEventRow
{
    internal override string Id => "you-attack";

    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.Source | TriggerOffer.SourcePermanent | TriggerOffer.Once
        | TriggerOffer.NewToken | TriggerOffer.AttackDeclaration | TriggerOffer.ControllerAttacks
        | (trigger is TriggerDef.PlayerAttacks { With: not null } ? TriggerOffer.AttackersAmount : TriggerOffer.None);

    internal override bool Matches(TriggerDef trigger) =>
        trigger is TriggerDef.PlayerAttacks { ByAnyPlayer: false, ByOpponent: false, AgainstEnchantedPlayer: false };
}
