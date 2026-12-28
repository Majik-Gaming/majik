using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents;

/// <summary>Judge a tap that can stock a linked combat-hit return or take an opponent's public graveyard resource.
/// Save an available attack for the current turn (CR 508.1a, 607.2a, 707.7).</summary>
public static class LinkedGraveyardExilePolicy
{
    public static bool? Worth(IActivatedAbility ability, GameContext game)
    {
        if (ability is not ActivatedAbility
            {
                Source: Permanent source,
                Definition: ActivatedAbilityDef
                {
                    Costs: [CostDef.TapSelf],
                    Effect: EffectDef.Sequence
                    {
                        Steps:
                        [
                            EffectDef.EachPlayerExiles { Who: ZoneCardChoosers.EachOpponent, From: ZoneType.Graveyard, Optional: false, ForLinked: true },
                            EffectDef.EachPlayerExiles { Who: ZoneCardChoosers.You, From: ZoneType.Graveyard, Optional: true, ForLinked: true },
                        ],
                    },
                },
            } activation) return null;

        var self = game.Self;
        if (game.ActivePlayer == self && game.CombatStillAhead && BlockLegality.CanAttack(source, out _)) return false;

        if (source.EffectiveAbilities.Any(candidate => candidate switch
            {
                TriggeredAbility trigger => IsLinkedHit(trigger, activation),
                ConditionalSelfGrant { IsUnderOwnSymbol: true, Ability: TriggeredAbility trigger } => IsLinkedHit(trigger, activation),
                _ => false,
            })
            && GraveyardExileChoicePolicy.Choose(self.Zones.Graveyard.CardsView, optional: true, BotIntent.StoreLinkedCreature) is not null)
            return true;

        foreach (var opponent in game.Opponents)
        {
            var given = GraveyardExileChoicePolicy.Choose(opponent.Zones.Graveyard.CardsView, optional: false, BotIntent.GiveUpGraveyardCard);
            if (given is not null && GraveyardHateActivationPolicy.UsableFromGraveyard(given)) return true;
        }
        return false;
    }

    private static bool IsLinkedHit(TriggeredAbility trigger, ActivatedAbility activation) =>
        trigger.CopyEffect == activation.CopyEffect && LinkedReturn(trigger) is not null;

    internal static EffectDef.ReturnExiledToBattlefield? LinkedReturn(TriggeredAbility trigger) =>
        trigger.Definition is
        {
            When: TriggerDef.CombatDamageSelf { To: TriggerPlayer.APlayer },
            Optional: false, If: null,
            Effect: EffectDef.ReturnExiledToBattlefield { OwnedByController: true } effect,
        } ? effect : null;

    internal static double HitReward(Permanent source, TriggeredAbility trigger, EffectDef.ReturnExiledToBattlefield effect)
    {
        if (source.Controller is not { } controller) return 0;
        double reward = 0;
        foreach (var card in source.ExiledBy(source.Ref, copyEffect: trigger.CopyEffect))
            if (card is Card { IsExiledFaceDown: false } && effect.Includes(card, controller))
                reward += SacrificeTradePolicy.CardValue(card) / (double)CreatureSacrificeActivationPolicy.PointsPerCard;
        return reward;
    }
}
