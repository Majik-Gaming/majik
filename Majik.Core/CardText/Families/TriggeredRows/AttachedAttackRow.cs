using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>The declaration of the source's host as an attacker (CR 301.5f, 303.4m, 508.3a).</summary>
internal sealed class AttachedAttackRow : TriggerEventRow
{
    internal override string Id => "attached-attack";
    internal override bool ReservesRecords => true;

    internal override TriggerOffer Offers(TriggerDef trigger) =>
        TriggerOffer.Source | TriggerOffer.Once | TriggerOffer.NewToken | TriggerOffer.SourcePermanent | ObjectAttackRow.AttackerOffers;

    internal override bool AcceptsPair(TriggerDef trigger, EffectDef effect) =>
        CounterThenRevealFirstLandRow.CounterOf(effect) is null;

    internal override bool Matches(TriggerDef trigger) =>
        trigger is TriggerDef.ObjectAttacks attack && ObjectAttacksTriggerFamily.AttachedSubject(attack) is not null;
}
