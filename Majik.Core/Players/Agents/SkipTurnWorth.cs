using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Definitions;
using Majik.Core.StateMachine;
using Majik.Core.Players.Agents.BotPolicies;

namespace Majik.Core.Players.Agents;

internal static class SkipTurnWorth
{
    internal static IActivatedAbility? LethalInCombat(GameContext game)
    {
        if (game.CurrentPhase != StepStateType.DeclareBlockers || game.Combat is null) return null;
        var cards = game.Self.Zones.Battlefield.CardsView;
        for (var i = 0; i < cards.Count; i++)
        {
            var abilities = cards[i].Abilities;
            for (var j = 0; j < abilities.Count; j++)
                if (abilities[j] is IActivatedAbility use && WorthPumping(use, game) == true
                    && ActivationCheck.AllAllow(CoreBotPolicies.ActivationCheckList.Engine, game, game.Self, use))
                    return use;
        }
        return null;
    }

    internal static bool? WorthPumping(IActivatedAbility ability, GameContext game)
    {
        if (ability is not ActivatedAbility { Source: Permanent source, Definition: ActivatedAbilityDef
            {
                Effect: EffectDef.Instructions { Steps: [
                    EffectDef.ModifyPt { Who: Affected.ThisObject, Power: QuantityDef.Fixed { Value: > 0 } boost },
                    EffectDef.SkipTurns] },
            } }) return null;
        if (source.Controller != game.Self || game.CurrentPhase != StepStateType.DeclareBlockers
            || game.Combat is not { CombatDamageDealt: false } combat || combat.IsBlocked(source)
            || combat.DefenderOf(source) is not Player defender) return false;
        var power = source.CombatDamagePower();
        return power < defender.LifeTotal && power + boost.Value >= defender.LifeTotal;
    }

    internal static int Of(GameContext game, int count)
    {
        // A quiet board still costs the next draw, land drop and untap. An opposing creature board raises that price.
        var card = CreatureSacrificeActivationPolicy.PointsPerCard;
        var urgency = 0;
        foreach (var opponent in ContextOpponents.Of(game.AllPlayers, game.Self))
        {
            foreach (var permanent in opponent.Zones.Battlefield.CardsView)
                if (permanent is Permanent { IsPresentOnBattlefield: true } creature && creature.IsEffectivelyCreature())
                    urgency += Math.Max(0, creature.GetEffectivePower());
        }

        return -count * (card * 3 + urgency);
    }
}
