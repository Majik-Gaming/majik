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

    // CR 104.4b, 120.7: a target named as the dealer could also be this ability's source.
    internal override bool Repeats(TriggerDef trigger, EffectDef effect) =>
        trigger is TriggerDef.DamageDealtSelf { CombatOnly: false }
        && effect.IncludesDamage(static damage => damage.Dealer is null or Affected.Target);

    protected override string SourceIn(TriggerDef.DamageDealtSelf trigger, DefinitionSourceWriter writer) =>
        $"new TriggerDef.DamageDealtSelf({writer.Self(trigger.PrintedReference)}{(trigger.CombatOnly ? ", CombatOnly: true" : "")})";
}
