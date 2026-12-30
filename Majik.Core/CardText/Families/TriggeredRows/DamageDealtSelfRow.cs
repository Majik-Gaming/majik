using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>The bearer's damage to all its recipients in one event (CR 120.4, 603.2c).</summary>
internal sealed class DamageDealtSelfRow : WatchedTriggerEventRow<TriggerDef.DamageDealtSelf>
{
    internal override string Id => "self-damage-dealt";
    internal override IEnumerable<TriggerDef> Examples =>
        [new TriggerDef.DamageDealtSelf("this creature"), new TriggerDef.DamageDealtSelf("this creature", CombatOnly: true)];
    internal override string? PrintedReference(TriggerDef trigger) => ((TriggerDef.DamageDealtSelf)trigger).PrintedReference;
    internal override string SourceReferenceParameter => nameof(TriggerDef.DamageDealtSelf.PrintedReference);

    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.Source | TriggerOffer.SourcePermanent
        | TriggerOffer.Once | TriggerOffer.NewToken | (trigger is TriggerDef.DamageDealtSelf { CombatOnly: true }
            ? TriggerOffer.CombatDamageDealtAmount : TriggerOffer.DamageDealtAmount);

    internal override bool Repeats(TriggerDef trigger, EffectDef effect) =>
        trigger is TriggerDef.DamageDealtSelf { CombatOnly: false }
        && (effect is EffectDef.DealDamage || effect.DealsDamageTo(_ => true));

    protected override string SourceIn(TriggerDef.DamageDealtSelf trigger, DefinitionSourceWriter writer) =>
        $"new TriggerDef.DamageDealtSelf({writer.Self(trigger.PrintedReference)}{(trigger.CombatOnly ? ", CombatOnly: true" : "")})";
}
