using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Stack;

namespace Majik.Core.Players.Agents;

/// <summary>What preventing a block this turn can add to the bot's own attack (CR 509.1). A restriction
/// already on the stack, or an attack with no eligible blockers, buys nothing.</summary>
internal static class TurnChangeWorth
{
    internal static int Unblockable(GameContext game, Permanent attacker)
    {
        if (attacker.Controller != game.Self || !attacker.IsPresentOnBattlefield || !attacker.IsEffectivelyCreature()
            || game.ActivePlayer != game.Self || attacker.CombatDamagePower() <= 0) return 0;
        var combat = game.Combat;
        var attacking = combat?.AttackOf(attacker) is not null;
        if (attacking && combat!.BlockersDeclared) return 0;
        var effects = game.Self.Game?.Services.Effects;
        if (!attacking && (!game.CanPrepareForCombat || attacker.IsTapped || !BlockLegality.CanAttackAfterUntap(attacker, effects)))
            return 0;

        foreach (var waiting in game.Stack.ObjectsTopFirst)
            if (waiting is ActivatedAbility { Definition: ActivatedAbilityDef { Effect: EffectDef.RestrictCombat restriction } } ability
                && restriction.HasInstructionValue && (restriction.Who is Affected.ThisObject && ability.Source == attacker
                    || restriction.Who is Affected.Target && OntoTheStack.TargetsOf(waiting).Contains(attacker)))
                return 0;
        foreach (var defender in game.AllPlayers)
        {
            if (defender == game.Self || defender.HasLost || attacking && combat!.DefenderOf(attacker) != defender) continue;
            if (defender.Zones.Battlefield.CardsView.OfType<Permanent>().Any(blocker => BlockLegality.CanBlock(blocker, attacker, effects)))
                return attacker.CombatDamagePower();
        }
        return 0;
    }
}
