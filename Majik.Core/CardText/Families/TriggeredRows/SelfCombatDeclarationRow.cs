using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>The source is declared as a blocker, or declared as either attacker or blocker (CR 508.3a, 509.3a).</summary>
internal sealed class SelfCombatDeclarationRow : TriggerEventRow
{
    internal override string Id => "self-combat-declaration";
    internal override bool Matches(TriggerDef trigger) => trigger is TriggerDef.AttacksOrBlocksSelf { SaysWhen: true };
    internal override TriggerOffer Offers(TriggerDef trigger) =>
        TriggerOffer.Source | TriggerOffer.SourcePermanent | TriggerOffer.Once | TriggerOffer.NewToken;
    internal override bool AcceptsPair(TriggerDef trigger, EffectDef effect) =>
        effect is EffectDef.SacrificeSource { AtEndOfCombat: true } or EffectDef.DelayedObjectAction;
}
