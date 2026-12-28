using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>Values rewards from visible abilities that trigger when creatures attack (CR 508.3, 508.6).</summary>
public static class AttackRewardPolicy
{
    /// <summary>One reward per ability on a directly attacked player, regardless of the number of attackers.</summary>
    public static IReadOnlyDictionary<Player, double>? ByDefender(GameContext ctx, Player attacker, AttackRequest? declaration = null)
    {
        Dictionary<Player, double>? rewards = null;
        for (var seatIndex = 0; seatIndex < ctx.AllPlayers.Count; seatIndex++)
        {
            var battlefield = ctx.AllPlayers[seatIndex].Zones.Battlefield.CardsView;
            for (var cardIndex = 0; cardIndex < battlefield.Count; cardIndex++)
            {
                if (battlefield[cardIndex] is not Permanent
                    { Enchanted: Player defender, Controller: { IsInGame: true } controller } aura
                    || controller != attacker && attacker.Game?.AreOpponents(controller.Id, attacker.Id) != true) continue;
                var worth = Worth(aura);
                if (worth == 0) continue;
                // An opposing Aura's controller gets their own batch even when the attacker gets one.
                if (controller != attacker) worth *= 0.75;
                rewards ??= [];
                rewards[defender] = rewards.GetValueOrDefault(defender) + worth;
            }
        }
        if (declaration is not null)
        {
            for (var i = 0; i < declaration.Eligible.Count; i++)
            {
                var source = declaration.Eligible[i];
                if (!HasHitReward(source)) continue;
                foreach (var defender in declaration.DefendersFor(source, declaration.Defenders).OfType<Player>())
                {
                    var worth = OnOpenHit(source, defender);
                    if (worth == 0) continue;
                    rewards ??= [];
                    rewards[defender] = rewards.GetValueOrDefault(defender) + worth;
                }
            }
        }
        return rewards;
    }

    private static bool HasHitReward(Permanent attacker)
    {
        if (attacker.Controller?.Game?.Services.Triggers.CombatForecastTriggers is not { Count: > 0 } triggers) return false;
        for (var i = 0; i < triggers.Count; i++)
        {
            var trigger = triggers[i];
            if (HitCount(trigger, attacker) is not null
                || ReferenceEquals(trigger.Source, attacker) && LinkedGraveyardExilePolicy.LinkedReturn(trigger) is not null)
                return true;
        }
        return false;
    }

    /// <summary>Value the rewards from a hit that the public battlefield cannot block (CR 510.2, 608.2h).</summary>
    public static double OnOpenHit(Permanent attacker, Player defender)
    {
        if (attacker.Controller?.Game?.Services.Triggers.CombatForecastTriggers is not { Count: > 0 } triggers) return 0;
        var counters = 0;
        double linkedReturn = 0;
        for (var i = 0; i < triggers.Count; i++)
        {
            var trigger = triggers[i];
            if (!ReferenceEquals(trigger.Source, attacker)) continue;
            var count = HitCount(trigger, attacker);
            var linked = LinkedGraveyardExilePolicy.LinkedReturn(trigger);
            if ((count is null && linked is null) || !trigger.IsActiveFace()
                || !attacker.EffectiveAbilities.Contains(trigger)) continue;
            if (count is not null) counters += count.Measure(attacker, attacker.Ref, defender);
            if (linked is not null) linkedReturn += LinkedGraveyardExilePolicy.HitReward(attacker, trigger, linked);
        }

        if (counters == 0 && linkedReturn == 0) return 0;
        var damage = attacker.CombatDamagePower();
        if (damage <= 0 || defender.Replacements?.Lessens(
                new DamageIntent(attacker, damage, TargetPlayer: defender) { IsCombatDamage = true }) == true) return 0;

        var needed = CombatDeclarationRules.MinBlockers(attacker);
        foreach (var card in BattlefieldGroupGatherer.ControlledBy(defender))
            if (card is Permanent blocker && BlockLegality.CanBlock(blocker, attacker, null) && --needed == 0) return 0;

        return linkedReturn + counters * CreatureSacrificeActivationPolicy.CounterBonus * (CombatAbilities.HasDoubleStrike(attacker) ? 2d : 1d);
    }

    private static QuantityDef.ControlledByNamedPlayer? HitCount(TriggeredAbility ability, Permanent attacker) =>
        ReferenceEquals(ability.Source, attacker) && ability.Definition is
        {
            When: TriggerDef.CombatDamageSelf,
            If: null, Optional: false,
            Effect: EffectDef.PutCountedCounters
            { Who: Affected.ThisObject, Count: QuantityDef.ControlledByNamedPlayer count, Counter: var counter },
        } && counter == CounterType.PlusOnePlusOne ? count : null;

    /// <summary>The host the caster can most readily attack, with threat breaking ties.</summary>
    public static Player? HostForCast(GameContext ctx, Player caster, TargetRequest request)
    {
        if (request.Description is not ("target player" or "target opponent") || request.MaxTargets != 1
            || ctx.Stack.BeingCast.LastOrDefault(cast => cast.Caster == caster)?.Card is not Permanent source
            || Worth(source) == 0) return null;
        return PickHost(caster, request.LegalCandidates.OfType<Player>());
    }

    // Read the installed grant so a copied Equipment can give the same advice (CR 707.2).
    internal static bool RewardsEquip(Permanent equipment) =>
        equipment.ActiveEffects?.RegisteredEffects.Any(effect => effect is DefinedStaticEffect
            {
                Grant.Ability.Def: TriggeredAbilityDef { When: TriggerDef.AttacksSelf },
            } grant && grant.Anchor == equipment && grant.Def.Affects.Equals(Selector.AttachedTo)
                && grant.HasCurrentObjectsAndAbility()) == true;

    /// <summary>Give an attached attack trigger to a creature that can attack this turn (CR 508.1a).</summary>
    public static Permanent? HostForEquip(GameContext ctx, TargetRequest request)
    {
        if (!request.EquipRewardsAttacking || !ctx.CanPrepareForCombat) return null;
        Permanent? best = null;
        foreach (var candidate in request.LegalCandidates)
        {
            if (candidate is not Permanent creature || !BlockLegality.CanAttack(creature, out _)) continue;
            if (best is null || creature.CombatDamagePower() > best.CombatDamagePower()) best = creature;
        }
        return best;
    }

    private static Player? PickHost(Player caster, IEnumerable<Player> candidates)
    {
        Player? bestHost = null;
        var bestRank = (Blockers: int.MaxValue, Threat: double.PositiveInfinity);
        foreach (var candidate in candidates)
        {
            if (caster.Game?.AreOpponents(caster.Id, candidate.Id) != true) continue;
            var rank = (candidate.Zones.Battlefield.CardsView.Creatures().Count(card => !card.IsTapped),
                -OpponentThreat.Score(caster, candidate));
            if (bestHost is not null && bestRank.CompareTo(rank) <= 0) continue;
            bestHost = candidate;
            bestRank = rank;
        }
        return bestHost;
    }

    private static double Worth(Permanent aura)
    {
        double worth = 0;
        foreach (var ability in aura.EffectiveAbilities)
            if (ability is TriggeredAbility
                {
                    Definition:
                    {
                        When: TriggerDef.PlayerAttacks { AgainstEnchantedPlayer: true },
                        Effect: EffectDef.AttackedPlayerRewards reward, Optional: false, If: null,
                    },
                })
                worth += reward.Creation is EffectDef.CreateCreatureTokens ? 2 : 1;
        return worth;
    }
}
