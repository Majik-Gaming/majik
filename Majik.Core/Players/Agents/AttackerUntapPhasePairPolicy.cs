using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.StateMachine;

namespace Majik.Core.Players.Agents;

/// <summary>Both bots look for an attack they can profitably repeat in the combat the spell adds.</summary>
public static class AttackerUntapPhasePairPolicy
{
    /// <summary>Whether this spell adds a combat the bot has no profitable earlier attacker for.</summary>
    public static bool HoldsSpell(GameContext game, SpellDefinition definition)
    {
        var delayed = definition.Effect is EffectDef.AdditionalCombatAfterSecondMain
            { UntapAtBeginning: Affected.CreaturesThatAttackedThisTurn };
        if (!delayed && definition.Effect is not EffectDef.Sequence
            { Steps: [EffectDef.Untap { Who: Affected.CreaturesThatAttackedThisTurn },
                EffectDef.AdditionalCombat { CombatAndMainAfterThisMain: true }] }) return false;

        var self = game.Self;
        if (self != game.ActivePlayer) return true;
        if (delayed)
        {
            if (game.CurrentPhase is null or >= StepStateType.End
                || self.Game?.Services.Registries.AdditionalCombats.CanEnqueueAfterSecondMain == false)
                return true;
        }
        else if (game.CurrentPhase?.IsMain() != true || game.TurnState is { AttackersDeclaredThisTurn: 0 })
            return true;

        // CR 702.88a: the upkeep offer and a first-main cast can both precede the first declaration.
        var canAttackBeforeUntap = delayed && game.CombatStillAhead;
        var effects = self.Game?.Services.Effects;
        var opponents = game.Opponents.Where(player => self.Game?.AreOpponents(self.Id, player.Id) != false).ToArray();
        foreach (var card in self.Zones.Battlefield.CardsView)
        {
            if (card is not Permanent creature) continue;
            if (!creature.AttackedOnTurn(game.TurnNumber) && (!canAttackBeforeUntap
                || CombatDeclarationRules.AttackerReason(creature, self, effects) is not null)) continue;
            if (creature.CombatDamagePower() <= 0 || creature.IsTapped && creature.Counters.Count(CounterType.Stun) > 0
                || !BlockLegality.CanAttackAfterUntap(creature, effects)) continue;
            foreach (var defender in CombatDeclarationRules.DefendersFor(creature, opponents, effects).OfType<Player>())
            {
                if (defender.Zones.Battlefield.CardsView.OfType<Permanent>().All(blocker =>
                    !BlockLegality.CanBlock(blocker, creature, effects)
                    || ProfitsThroughBlock(creature, blocker)))
                    return false;
            }
        }
        return true;
    }

    private static bool ProfitsThroughBlock(Permanent attacker, Permanent blocker)
    {
        var dealt = attacker.CombatDamagePower();
        var lethalToBlocker = CombatAbilities.HasDeathtouch(attacker)
            ? 1 : Math.Max(1, blocker.GetEffectiveToughness() - blocker.MarkedDamage);
        var killsBlocker = dealt >= lethalToBlocker && !CombatAbilities.HasIndestructible(blocker);
        var blockerCouldStrike = !killsBlocker || !CombatAbilities.HasFirstOrDoubleStrike(attacker)
            || CombatAbilities.HasFirstOrDoubleStrike(blocker);
        var returned = blocker.CombatDamagePower();
        var survives = !blockerCouldStrike || returned <= 0 || CombatAbilities.HasIndestructible(attacker)
            || returned + attacker.MarkedDamage < attacker.GetEffectiveToughness() && !CombatAbilities.HasDeathtouch(blocker);
        return survives && (killsBlocker || CombatAbilities.HasKeyword(attacker, "Trample") && dealt > lethalToBlocker);
    }
}
