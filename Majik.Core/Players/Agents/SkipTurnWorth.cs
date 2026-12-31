using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Combat;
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

    /// <summary>Whether returning, destroying or exiling a group is worth the turns that the same effect skips. Null for any
    /// other effect.</summary>
    internal static bool? WorthRemoving(EffectDef effect, Permanent? source, GameContext game) =>
        effect is EffectDef.Instructions { Steps: [{ Removes: { } group } removal, EffectDef.SkipTurns skip] }
            ? GroupRemovalPolicy.PointsFrom(removal, source, game)
                + Of(game, skip.Count, source, permanent => permanent != source && group.Includes(permanent, game.Self, source)) > 0
            : null;

    /// <summary>Whether skipping the next <paramref name="turns"/> turns (CR 614.10) lets the opposing boards, as they
    /// stand, win before the bot's next turn. Every opponent attacks the bot once more for each skipped turn. In each combat
    /// an untapped creature of the bot blocks the largest attacker it can and is there again only if it survives. A
    /// position lost before the first skipped turn is not lost by skipping.</summary>
    internal static bool LosesTheGame(Player self, IReadOnlyList<Player> players, int turns, Permanent? entrant = null,
        Func<Permanent, bool>? gone = null)
    {
        var effects = self.Game?.Services.Effects;
        var blockers = Creatures(self).Where(static creature => !creature.IsTapped).ToList();
        if (entrant is { IsPresentOnBattlefield: false }) blockers.Add(entrant);
        blockers.Sort(static (a, b) => b.GetEffectiveToughness().CompareTo(a.GetEffectiveToughness()));
        var armies = players.Where(player => !player.HasLost && ContextOpponents.AreOpposed(self, player))
            .Select(player => Creatures(player).Where(creature => OpponentThreat.CanAttackSeat(creature, self))
                .OrderByDescending(OpponentThreat.AttackDamage).ToList()).ToList();
        var harm = new OpponentThreat.Harm();
        for (var round = 0; round <= turns; round++)
        {
            foreach (var army in armies)
            {
                var ready = blockers.ToList();
                foreach (var attacker in army.ToList())
                {
                    var through = OpponentThreat.AttackDamage(attacker);
                    var blocker = ready.Find(creature => BlockLegality.CanBlockAfterUntap(creature, attacker, effects));
                    if (blocker is not null)
                    {
                        ready.Remove(blocker);
                        through = CombatAbilities.HasTrample(attacker) ? Math.Max(0, through - blocker.GetEffectiveToughness()) : 0;
                        if (attacker.CombatDamagePower() >= blocker.GetEffectiveToughness()) blockers.Remove(blocker);
                        if (blocker.CombatDamagePower() >= attacker.GetEffectiveToughness()) army.Remove(attacker);
                    }
                    harm += OpponentThreat.HarmOf(attacker, through);
                }
            }
            if (harm.Kills(self)) return round > 0;
        }
        return false;

        IEnumerable<Permanent> Creatures(Player player) => player.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Where(permanent => permanent.IsPresentOnBattlefield && permanent.IsEffectivelyCreature() && gone?.Invoke(permanent) != true);
    }

    internal static int Of(GameContext game, int count, Permanent? entrant = null, Func<Permanent, bool>? gone = null)
    {
        if (LosesTheGame(game.Self, game.AllPlayers, count, entrant, gone)) return -SacrificeGain.Win;

        // A quiet board still costs the next draw, land drop and untap. An opposing creature board raises that price.
        var card = CreatureSacrificeActivationPolicy.PointsPerCard;
        var urgency = 0;
        foreach (var opponent in ContextOpponents.Of(game.AllPlayers, game.Self))
        {
            foreach (var permanent in opponent.Zones.Battlefield.CardsView)
                if (permanent is Permanent { IsPresentOnBattlefield: true } creature && creature.IsEffectivelyCreature()
                    && gone?.Invoke(creature) != true)
                    urgency += Math.Max(0, creature.GetEffectivePower());
        }

        return -count * (card * 3 + urgency);
    }
}
