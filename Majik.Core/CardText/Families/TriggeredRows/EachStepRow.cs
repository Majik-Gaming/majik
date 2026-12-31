using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Each player's upkeep or combat, including extra turns and phases (CR 500.7–9, 503.1a, 507.2). The event supplies
/// the active player. The controller of the firing still answers for "you" (CR 109.5, 603.3a).</summary>
internal sealed class EachStepRow : TriggerEventRow
{
    internal override string Id => "each-step";
    internal override bool Matches(TriggerDef trigger) => trigger is TriggerDef.EachUpkeep or TriggerDef.EachCombat;
    // Upkeep conditions read either the player beginning upkeep or the firing's controller (CR 603.4).
    internal override bool AcceptsCondition(TriggerDef trigger, ConditionDef? condition) =>
        trigger is not TriggerDef.EachUpkeep || condition is null or ConditionDef.YouControlNone or ConditionDef.YouAreTheMonarch
            or ConditionDef.PreviousTurn or ConditionDef.HasAttached { SaysThisCreature: true }
            or ConditionDef.SourceTapState { ChecksEnchantedCreature: true } or ConditionDef.PlayerCount
        {
            Who: ConditionDef.CountSubject.ThatPlayer, Measure: ConditionDef.CountMeasure.Hand,
        };
    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.Source | TriggerOffer.SourcePermanent
        | TriggerOffer.TurnPlayer | TriggerOffer.Player
        | (trigger is TriggerDef.EachUpkeep ? TriggerOffer.NewToken | TriggerOffer.Once | TriggerOffer.Host : TriggerOffer.None);
    internal override bool AcceptsInstruction(TriggerDef trigger, EffectDef effect) =>
        trigger is TriggerDef.EachUpkeep || effect is EffectDef.ShareKeywords
        or EffectDef.DealDamage { Recipient: Affected.TriggeringPlayer { SaysThem: true }, Amount: QuantityDef.Fixed }
        or EffectDef.CreateCreatureTokens { Abilities: [QuotedAbilityDef] }
        or EffectDef.PlayersDraw { Who: Drawers.TriggeringPlayer }
        or EffectDef.PlayersDiscard { Who: Drawers.TriggeringPlayer, UnlessKind: null }
        or EffectDef.Mill { Who: Drawers.TriggeringPlayer }
        or EffectDef.PutCountedCounters { Count: QuantityDef.ControlledByNamedPlayer { Who: QuantityDef.CountedPlayer.TurnPlayer } };
}
