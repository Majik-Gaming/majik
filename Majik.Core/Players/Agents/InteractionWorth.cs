using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Rules;
using Majik.Core.Spells;
using Majik.Core.Stack;
using Majik.Core.StateMachine;

namespace Majik.Core.Players.Agents;

/// <summary>Values the opposing object removed from the stack and the combat damage a turn-wide shield would save.</summary>
internal static class InteractionWorth
{
    internal static int Counter(GameContext game, IStackObject target)
    {
        if (game.Stack.IsResolving(target) || !CounterRules.CanBeCountered(target)) return 0;
        var self = game.Self;
        if (target.Controller == self || self.Game?.AreOpponents(self.Id, target.Controller.Id) == false) return -1;
        return StackEntry.Unwrap(target) is ISpell spell ? 2 * SpellManaValue.Of(spell) + 1 : 5;
    }

    internal static int Fog(GameContext game, Func<Permanent, bool>? givesUp = null)
    {
        // Wait until blockers have been declared so an available block is not mistaken for a lethal hit (CR 509.1h).
        if (game.Combat is not { BlockersDeclared: true, CombatDamageDealt: false } combat || combat.AttackRecords.IsEmpty
            || game.CurrentPhase == StepStateType.EndOfCombat || game.Self.Game?.Services.Replacements is not { } bus)
            return 0;

        var self = game.Self;
        var battlefield = game.AllPlayers.SelectMany(seat => seat.Zones.Battlefield.CardsView)
            .OfType<Permanent>().Where(permanent => permanent.IsPresentOnBattlefield).ToDictionary(permanent => permanent.Ref);
        var blockers = combat.BlockRecords.ToLookup(block => block.Attacker);
        var players = game.AllPlayers.ToDictionary(player => player.Id);
        var ownHarm = new OpponentThreat.Harm();
        var enemyDamage = 0;
        var spared = 0;
        foreach (var attack in combat.AttackRecords)
        {
            if (!battlefield.TryGetValue(attack.Attacker, out var attacker) || givesUp?.Invoke(attacker) == true) continue;
            var remaining = OpponentThreat.AttackDamage(attacker);
            var damageBack = 0;
            var deathtouch = false;
            foreach (var block in blockers[attack.Attacker])
            {
                if (!battlefield.TryGetValue(block.Blocker, out var blocker) || givesUp?.Invoke(blocker) == true) continue;
                var lethal = CombatDamageAssignment.Lethal(attacker, blocker);
                if (remaining >= lethal && !CombatAbilities.HasIndestructible(blocker) && Prevents(blocker, lethal, attacker))
                    spared += Signed(blocker, blocker.Controller);
                remaining = Math.Max(0, remaining - lethal);
                var hit = OpponentThreat.AttackDamage(blocker);
                if (!Prevents(attacker, hit, blocker)) continue;
                damageBack += hit;
                deathtouch |= CombatAbilities.HasDeathtouch(blocker);
            }

            if (!CombatAbilities.HasIndestructible(attacker)
                && (deathtouch || damageBack >= attacker.GetEffectiveToughness() - attacker.MarkedDamage))
                spared += Signed(attacker, attacker.Controller);
            if (attack.Target.IsPlayer && players.TryGetValue(attack.Target.DefendingPlayer, out var defender)
                && (!combat.WasBlocked(attack.Attacker) || CombatAbilities.HasTrample(attacker))
                && Prevents(defender, remaining, attacker))
            {
                if (ReferenceEquals(defender, self))
                {
                    if (OpponentThreat.CommanderKills(self, attacker, remaining)) return 10_000;
                    ownHarm += OpponentThreat.HarmOf(attacker, remaining);
                }
                else if (attacker.Controller == self) enemyDamage += remaining;
            }
        }

        // Keeping a player alive outweighs any ordinary permanent payment.
        if (ownHarm.Kills(self)) return 10_000;
        return ownHarm.Life + ownHarm.Poison + spared - enemyDamage;

        bool Prevents(object target, int amount, Permanent source) =>
            amount > 0 && DamageFunnel.IntentFor(target, amount, source, combat: true) is { } hit
            && !bus.CantBePrevented(hit) && !bus.Lessens(hit);

        int Signed(Permanent permanent, Player? controller) => controller == self ? SacrificeTradePolicy.GiveUpValue(permanent)
            : -SacrificeTradePolicy.GiveUpValue(permanent);
    }
}
