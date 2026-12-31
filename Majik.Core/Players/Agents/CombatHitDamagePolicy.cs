using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Effects;

namespace Majik.Core.Players.Agents;

/// <summary>Public pressure from an attacker's damage trigger, for both bots' attacks and casts (CR 510.2, 603.2).</summary>
internal static class CombatHitDamagePolicy
{
    internal static EffectDef.DealDamage? Instruction(TriggeredAbilityDef? frame) => frame is
    {
        When: TriggerDef.CombatDamageSelf, If: null, Optional: false,
        Effect: EffectDef.DealDamage
        {
            Dealer: null, Recipient: null, Amount: QuantityDef.TriggeringCombatDamage or QuantityDef.Fixed,
            Players: DamagedPlayers.OpponentsExceptTriggeringPlayer,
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
                || opponent == defender) continue;
            var arriving = StandingDamageForecast.Arriving(opponent.Replacements, opponent, amount, source) * strikes;
            if (arriving <= 0) continue;

            var harm = infect ? new OpponentThreat.Harm(0, arriving) : new OpponentThreat.Harm(arriving, 0);
            // Eliminating a seat matters beyond the life lost. Infect applies here; toxic is specific to combat (CR 702.164c).
            points += arriving + (harm.Kills(opponent) ? 12 : 0);
        }
        return points;
    }
}
