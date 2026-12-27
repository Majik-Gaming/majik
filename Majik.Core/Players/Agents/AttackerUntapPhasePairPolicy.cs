using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.StateMachine;

namespace Majik.Core.Players.Agents;

/// <summary>Both bots save these spells for a main phase where an earlier attacker can profit from another combat.</summary>
public static class AttackerUntapPhasePairPolicy
{
    /// <summary>Whether this spell adds a combat the bot has no profitable earlier attacker for.</summary>
    public static bool HoldsSpell(GameContext game, SpellDefinition definition)
    {
        if (definition.Effect is not EffectDef.Sequence
            { Steps: [EffectDef.Untap { Who: Affected.CreaturesThatAttackedThisTurn },
                EffectDef.AdditionalCombat { CombatAndMainAfterThisMain: true }] }) return false;

        var self = game.Self;
        if (self != game.ActivePlayer || game.CurrentPhase?.IsMain() != true
            || game.TurnState is { AttackersDeclaredThisTurn: 0 }) return true;

        var effects = self.Game?.Services.Effects;
        var opponents = game.Opponents.Where(player => self.Game?.AreOpponents(self.Id, player.Id) != false).ToArray();
        foreach (var card in self.Zones.Battlefield.CardsView)
        {
            if (card is not Permanent creature || !creature.AttackedOnTurn(game.TurnNumber)
                || creature.CombatDamagePower() <= 0
                || creature.IsTapped && creature.Counters.Count(CounterType.Stun) > 0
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
