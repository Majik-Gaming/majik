using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;

namespace Majik.Core.Players.Agents;

/// <summary>Public pressure from an attacker's damage trigger, for both bots' attacks, blocks and casts (CR 510.2, 603.2).</summary>
public static class CombatHitDamagePolicy
{
    internal static EffectDef.DealDamage? Instruction(TriggeredAbilityDef? frame) => frame is
    {
        When: TriggerDef.CombatDamageSelf, If: null, Optional: false,
        Effect: EffectDef.DealDamage
        {
            Dealer: null, Recipient: null, Amount: QuantityDef.TriggeringCombatDamage or QuantityDef.Fixed,
            Players: DamagedPlayers.Opponents or DamagedPlayers.OpponentsExceptTriggeringPlayer,
        } damage,
    } ? damage : null;

    internal static int Pressure(EffectDef.DealDamage instruction, Permanent source, Player controller, Player defender, int hit)
    {
        if (hit <= 0 || controller.Game is not { } game) return 0;

        var amount = instruction.Amount is QuantityDef.Fixed fixedAmount ? fixedAmount.Value : hit;
        var infect = CombatAbilities.HasInfect(source);
        var strikes = CombatAbilities.HasDoubleStrike(source) ? 2 : 1;
        var points = 0;
        foreach (var opponent in game.Players)
        {
            if (!opponent.IsInGame || !ContextOpponents.AreOpposed(controller, opponent)
                || opponent == defender && instruction.Players == DamagedPlayers.OpponentsExceptTriggeringPlayer
                || opponent.Replacements?.Lessens(new DamageIntent(source, amount, TargetPlayer: opponent)) == true) continue;

            var harm = infect ? new OpponentThreat.Harm(0, amount * strikes) : new OpponentThreat.Harm(amount * strikes, 0);
            // Eliminating a seat matters beyond the life lost. Infect applies here; toxic is specific to combat (CR 702.164c).
            points += amount * strikes + (harm.Kills(opponent) ? 12 : 0);
        }
        return points;
    }

    /// <summary>The extra pressure a blocker may cut off by stopping the hit on its own controller.</summary>
    public static int BlockPriority(Permanent attacker, Player defender)
    {
        if (attacker.Controller is not { Game.Players.Count: > 1 } controller) return 0;
        var abilities = attacker.EffectiveAbilities;
        var pressure = 0;
        for (var i = 0; i < abilities.Count; i++)
        {
            if (abilities[i] is not TriggeredAbility trigger || !trigger.IsActiveFace()
                || Instruction(trigger.Definition) is not { } damage) continue;
            if (defender.Game?.Combat?.AttackedPermanent(attacker) == true
                || !AttackRewardPolicy.CanDealCombatDamage(attacker, defender)) return 0;
            pressure += Pressure(damage, attacker, controller, defender, attacker.CombatDamagePower());
        }
        return pressure;
    }
}
