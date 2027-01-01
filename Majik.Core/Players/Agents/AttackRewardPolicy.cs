using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players.Agents.BotPolicies;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>Values rewards from visible abilities that trigger when creatures attack (CR 508.3, 508.6).</summary>
public static class AttackRewardPolicy
{
    internal static WatchedCombatForecast? WatchDeclaration(Player attacker) => WatchedCombatForecast.For(attacker);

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
            if (DungeonChoices.InitiativePrey(attacker) is { } holder)
                foreach (var creature in declaration.Eligible)
                {
                    if (!declaration.DefendersFor(creature, declaration.Defenders).Contains(holder)
                        || !CanHitPlayerUnblocked(creature, holder)) continue;
                    rewards ??= [];
                    rewards[holder] = rewards.GetValueOrDefault(holder) + DungeonChoices.InitiativeValue;
                    break;
                }
            if (SpeedChoices.CanAdvance(attacker))
                foreach (var defender in declaration.Defenders.OfType<Player>())
                    if (declaration.Eligible.Any(source => declaration.DefendersFor(source, declaration.Defenders).Contains(defender)
                        && CanHitPlayerUnblocked(source, defender)))
                    {
                        rewards ??= [];
                        rewards[defender] = rewards.GetValueOrDefault(defender) + SpeedChoices.AdvanceValue;
                    }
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
            if (GroupedHitAttackValue.For(attacker) is { } grouped)
                foreach (var defender in declaration.Defenders.OfType<Player>())
                {
                    var worth = grouped.Against(defender, declaration.Eligible, declaration)?.Score(declaration.Eligible) ?? 0;
                    if (worth == 0) continue;
                    rewards ??= [];
                    rewards[defender] = rewards.GetValueOrDefault(defender) + worth;
                }
        }
        return rewards;
    }

    private static bool HasHitReward(Permanent attacker)
    {
        if (RingChoices.HasStage(attacker, 4)) return true;
        if (attacker.Controller?.Game?.Services.Triggers.CombatForecastTriggers is not { Count: > 0 } triggers) return false;
        for (var i = 0; i < triggers.Count; i++)
        {
            var trigger = triggers[i];
            if (CombatHitValue.Watches(trigger.Definition) || HitCount(trigger, attacker) is not null
                || ReferenceEquals(trigger.Source, attacker) && (LinkedGraveyardExilePolicy.LinkedReturn(trigger) is not null
                    || CombatHitDamagePolicy.Instruction(trigger.Definition) is not null))
                return true;
        }
        return false;
    }

    /// <summary>Value the rewards from a hit that the public battlefield cannot block (CR 510.2, 608.2h).</summary>
    public static double OnOpenHit(Permanent attacker, Player defender) => OnOpenHit(attacker, defender, out _);

    /// <summary>Include the value of damage the triggered instruction sends across the table.</summary>
    public static double OnOpenHit(Permanent attacker, Player defender, out int damageWorth)
    {
        damageWorth = 0;
        var ring = RingChoices.HasStage(attacker, 4) && CanHitPlayerUnblocked(attacker, defender)
            ? RingChoices.LifeLossToOtherOpponents(attacker, defender) : 0;
        if (attacker.Controller?.Game?.Services.Triggers.CombatForecastTriggers is not { Count: > 0 } triggers) return ring;
        var counters = 0;
        double linkedReturn = 0;
        var pressure = 0;
        var watched = 0d;
        CombatHitValue.Hits? forecast = null;
        for (var i = 0; i < triggers.Count; i++)
        {
            var trigger = triggers[i];
            watched += CombatHitValue.OnHit(trigger, attacker, defender, ref forecast);
            if (!ReferenceEquals(trigger.Source, attacker)) continue;
            var count = HitCount(trigger, attacker);
            var linked = LinkedGraveyardExilePolicy.LinkedReturn(trigger);
            var damageEffect = CombatHitDamagePolicy.Instruction(trigger.Definition);
            if ((count is null && linked is null && damageEffect is null) || !trigger.IsActiveFace()
                || !attacker.EffectiveAbilities.Contains(trigger)) continue;
            if (count is not null) counters += count.Measure(attacker, attacker.Ref, defender);
            if (linked is not null) linkedReturn += LinkedGraveyardExilePolicy.HitReward(attacker, trigger, linked);
            if (damageEffect is not null && attacker.Controller is { } controller)
                pressure += CombatHitDamagePolicy.Pressure(damageEffect, attacker, controller, defender, attacker.CombatDamagePower());
        }

        // The defender chooses whether to block, so a blocker doesn't make a hit that loses the game safe (CR 509.1a).
        if (watched <= -SacrificeGain.Win / 2) return watched;
        if (counters == 0 && linkedReturn == 0 && pressure == 0 && watched == 0) return ring;
        var connects = forecast is { } hits ? hits.First > 0 : CanDealCombatDamage(attacker, defender);
        if (!connects || !LacksBlockers(attacker, defender)) return ring;
        damageWorth = pressure;
        return ring + damageWorth + linkedReturn + watched
            + counters * CreatureSacrificeActivationPolicy.CounterBonus * (CombatAbilities.HasDoubleStrike(attacker) ? 2d : 1d);
    }

    internal static bool CanHitPlayerUnblocked(Permanent attacker, Player defender)
        => CanDealCombatDamage(attacker, defender) && LacksBlockers(attacker, defender);

    private static bool LacksBlockers(Permanent attacker, Player defender)
    {
        var needed = CombatDeclarationRules.MinBlockers(attacker);
        foreach (var card in BattlefieldGroupGatherer.ControlledBy(defender))
            if (card is Permanent blocker && BlockLegality.CanBlock(blocker, attacker, null) && --needed == 0) return false;
        return true;
    }

    internal static bool CanDealCombatDamage(Permanent attacker, Player defender)
    {
        var damage = attacker.CombatDamagePower();
        return StandingDamageForecast.Arriving(defender.Replacements, defender, damage, attacker, combat: true) > 0;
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
    private static TriggeredAbilityDef? AttackGrant(Permanent equipment)
    {
        if (equipment.ActiveEffects is not { } effects) return null;
        foreach (var effect in effects.RegisteredEffects)
            if (effect is DefinedStaticEffect
                {
                    Grant.Ability.Def: TriggeredAbilityDef { When: TriggerDef.AttacksSelf } granted,
                } grant && grant.Anchor == equipment && grant.Def.Affects.Equals(Selector.AttachedTo)
                && grant.HasCurrentObjectsAndAbility()) return granted;
        return null;
    }

    internal static bool RewardsEquip(Permanent equipment) => AttackGrant(equipment) is not null;

    // The attachment that a granted attack trigger looks for on the bearer's companions, as its condition or its count.
    private static CardSubtype? WantedOnOthers(TriggeredAbilityDef? granted)
    {
        if (granted?.When is TriggerDef.AttacksSelf { While: ConditionDef.YouControl { Filter: var other } })
            return CountNoun.CarriedByOthers(other);
        return granted?.Effect is EffectDef.WhereX { Amount: QuantityDef.InView { Expression: var count } }
            && CountNoun.BattlefieldGroup(count) is { } others ? CountNoun.CarriedByOthers(others.Filter) : null;
    }

    /// <summary>Give an attached attack trigger to a creature that can attack this turn (CR 508.1a). A trigger that looks for a
    /// kind of attachment on other creatures goes to one that carries no other of that kind, so each bearer counts for the
    /// rest; the greatest power decides between equals.</summary>
    public static Permanent? HostForEquip(GameContext ctx, TargetRequest request)
    {
        if (request.AttackRewardingEquipment is not { } equipment || !ctx.CanPrepareForCombat) return null;
        var wanted = WantedOnOthers(AttackGrant(equipment));
        Permanent? best = null;
        var bestCarries = false;
        foreach (var candidate in request.LegalCandidates)
        {
            if (candidate is not Permanent creature || !BlockLegality.CanAttack(creature, out _)) continue;
            var carries = wanted is { } subtype && CarriesAnother(creature, equipment, subtype);
            if (best is not null && (carries == bestCarries
                    ? creature.CombatDamagePower() <= best.CombatDamagePower() : carries)) continue;
            best = creature;
            bestCarries = carries;
        }
        return best;
    }

    private static bool CarriesAnother(Permanent creature, Permanent equipment, CardSubtype subtype)
    {
        foreach (var worn in creature.Attachments)
            if (worn != equipment && CurrentCharacteristics.HasSubtype(worn, subtype)) return true;
        return false;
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
                worth += reward.Creation.RepeatedAttackRewardValue;
        return worth;
    }
}
