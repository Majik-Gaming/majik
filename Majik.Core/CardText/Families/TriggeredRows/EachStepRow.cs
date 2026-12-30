using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>Each player's upkeep or combat, including extra phases (CR 500.8–9, 503.1a, 507.2).</summary>
internal sealed class EachStepRow : TriggerEventRow
{
    internal override string Id => "each-step";
    internal override bool Matches(TriggerDef trigger) => trigger is TriggerDef.EachUpkeep or TriggerDef.EachCombat;
    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.Source | TriggerOffer.SourcePermanent
        | TriggerOffer.TurnPlayer | TriggerOffer.Player
        | (trigger is TriggerDef.EachUpkeep ? TriggerOffer.NewToken | TriggerOffer.Once : TriggerOffer.None);
    internal override bool AcceptsInstruction(TriggerDef trigger, EffectDef effect) =>
        trigger is TriggerDef.EachUpkeep || effect is EffectDef.ShareKeywords
        or EffectDef.DealDamage { Recipient: Affected.TriggeringPlayer { SaysThem: true }, Amount: QuantityDef.Fixed }
        or EffectDef.CreateCreatureTokens { Abilities: [QuotedAbilityDef] }
        or EffectDef.PlayersDraw { Who: Drawers.TriggeringPlayer }
        or EffectDef.PlayersDiscard { Who: Drawers.TriggeringPlayer, UnlessKind: null }
        or EffectDef.Mill { Who: Drawers.TriggeringPlayer }
        or EffectDef.PutCountedCounters { Count: QuantityDef.ControlledByNamedPlayer { Who: QuantityDef.CountedPlayer.TurnPlayer } };
}
