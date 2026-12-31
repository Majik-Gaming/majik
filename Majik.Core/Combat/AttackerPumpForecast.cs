using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;

namespace Majik.Core.Combat;

/// <summary>Projects mandatory per-attacker turn changes from public battlefield information.</summary>
public sealed class AttackerPumpForecast
{
    private readonly List<(TriggerDef.ObjectAttacks When, Permanent Source, int Power, int Toughness)>? _qualified;
    private readonly int _counted;
    private readonly int _power;
    private readonly int _toughness;
    private readonly List<(TriggerDef When, Permanent Source, int Count)>? _counters;
    private readonly Player _controller;
    private readonly StaticCombatPolicy? _statics;
    private readonly Dictionary<Permanent, IReadOnlySet<CardSubtype>> _types = [];

    private AttackerPumpForecast(int counted, int power, int toughness,
        List<(TriggerDef When, Permanent Source, int Count)>? counters, Player controller, StaticCombatPolicy? statics,
        List<(TriggerDef.ObjectAttacks When, Permanent Source, int Power, int Toughness)>? qualified = null)
    {
        _qualified = qualified;
        _counted = counted;
        _power = power;
        _toughness = toughness;
        _counters = counters;
        _controller = controller;
        _statics = statics;
    }

    public static AttackerPumpForecast? For(Player controller)
    {
        var grantsDoubleStrike = false;
        var counted = 0;
        var power = 0;
        var toughness = 0;
        List<(TriggerDef When, Permanent Source, int Count)>? placed = null;
        List<(TriggerDef.ObjectAttacks When, Permanent Source, int Power, int Toughness)>? qualified = null;
        // The registered combat triggers, not the board: a game without one of these pays for an empty list.
        var statics = StaticCombatPolicy.For(controller, forecastAttack: true);
        if (controller.Game?.Services.Triggers.CombatForecastTriggers is not { Count: > 0 } triggers)
            return statics is null ? null : new(0, 0, 0, null, controller, statics);
        for (var i = 0; i < triggers.Count; i++)
        {
            var trigger = triggers[i];
            if (trigger.Definition is not { } frame) continue;
            if (GrantsDoubleStrike(frame) && trigger.Source is Permanent { IsPresentOnBattlefield: true } bearer
                && bearer.Controller == controller && trigger.IsActiveFace() && bearer.EffectiveAbilities.Contains(trigger))
                grantsDoubleStrike = true;
            var pump = AttackerPump.Projected(frame);
            var counters = pump is null ? AttackerCounters.Of(frame) : 0;
            if ((pump is null && counters == 0)
                || trigger.Source is not Permanent { IsPresentOnBattlefield: true } source
                || !ReferenceEquals(source.Controller, controller) || !trigger.IsActiveFace()) continue;
            if (pump is null)
            {
                (placed ??= []).Add((frame.When, source, counters));
                continue;
            }
            if (!AttackerPump.Watches(frame.When) && frame.When is TriggerDef.ObjectAttacks watch)
            {
                (qualified ??= []).Add((watch, source, pump.Power.Printed.GetValueOrDefault(),
                    pump.Toughness.Printed.GetValueOrDefault()));
                continue;
            }
            if (pump.Power is QuantityDef.OtherAttackingCreaturesSharingType) counted++;
            else power += pump.Power.Printed.GetValueOrDefault();
            toughness += pump.Toughness.Printed.GetValueOrDefault();
        }
        return !grantsDoubleStrike && counted == 0 && power == 0 && toughness == 0 && placed is null && statics is null && qualified is null
            ? null : new(counted, power, toughness, placed, controller, statics, qualified);
    }

    public Dictionary<Permanent, (int Damage, int Toughness)> Project(IReadOnlyList<Permanent> attackers) =>
        Project(attackers, out _);

    internal Dictionary<Permanent, (int Damage, int Toughness)> Project(IReadOnlyList<Permanent> attackers,
        out StaticCombatPolicy.Projection? combat)
    {
        combat = attackers.Count > 0 ? _statics?.After(attackers) : null;
        var stats = new Dictionary<Permanent, (int, int)>(attackers.Count);
        foreach (var attacker in attackers)
        {
            var counters = 0;
            if (_counters is not null)
                foreach (var (when, source, count) in _counters)
                    if (AttackerCounters.Reaches(when, attacker, source, _controller)) counters += count;
            var power = _power + counters;
            var addedToughness = _toughness + counters;
            if (_qualified is not null)
                foreach (var (when, source, boost, protection) in _qualified)
                    if (when.Subject.Matches(attacker, source, _controller, atDeclaration: true))
                    {
                        power += boost;
                        addedToughness += protection;
                    }
            if (_counted != 0)
            {
                var types = TypesOf(attacker);
                foreach (var peer in attackers)
                    if (peer != attacker && CreatureTypes.Share(types, TypesOf(peer)))
                        power += _counted;
            }
            var delta = combat?.SizeDelta(attacker) ?? default;
            var toughness = attacker.GetEffectiveToughness() + addedToughness + delta.Toughness;
            var damage = attacker.ActiveEffects?.AssignsByToughness(attacker) == true
                ? toughness : attacker.GetEffectivePower() + power + delta.Power;
            stats.Add(attacker, (Math.Max(0, damage), toughness));
        }
        return stats;
    }

    /// <summary>What the attack deals unblocked with the bonuses, across both strikes (CR 510.4, 702.4b).</summary>
    public int UnblockedDamage(IReadOnlyList<Permanent> attackers)
    {
        var total = 0;
        foreach (var (attacker, stats) in Project(attackers, out var combat))
            total += (combat?.Has(attacker, "Double strike") ?? CombatAbilities.HasDoubleStrike(attacker))
                || GainsDoubleStrikeWhenAttacking(attacker)
                ? stats.Damage * 2 : stats.Damage;
        return total;
    }

    /// <summary><see cref="CombatDamageAssignment.EstimateUnblockedDamage"/> of a creature <paramref name="boosted"/>
    /// may hold with its projected damage.</summary>
    public static int UnblockedDamage(Permanent attacker, IReadOnlyDictionary<Permanent, (int Damage, int Toughness)>? boosted) =>
        boosted is not null && boosted.TryGetValue(attacker, out var stats)
            ? BothStrikes(attacker, stats.Damage) : CombatDamageAssignment.EstimateUnblockedDamage(attacker);

    private static int BothStrikes(Permanent attacker, int damage) =>
        CombatAbilities.HasDoubleStrike(attacker) || GainsDoubleStrikeWhenAttacking(attacker) ? damage * 2 : damage;

    private static bool GainsDoubleStrikeWhenAttacking(Permanent attacker)
    {
        if (attacker.Controller?.Game?.Services.Triggers.CombatForecastTriggers is not { Count: > 0 } triggers) return false;
        foreach (var trigger in triggers)
            if (ReferenceEquals(trigger.Source, attacker) && trigger.Definition is { } frame && GrantsDoubleStrike(frame)
                && trigger.IsActiveFace() && attacker.EffectiveAbilities.Contains(trigger))
                return true;
        return false;
    }

    private static bool GrantsDoubleStrike(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.AttacksSelf { While: null }, If: null, Optional: false,
        Effect: EffectDef.GrantKeywords { Who: Affected.ThisObject, Keywords: [{ Name: "Double strike" }] },
    };

    private IReadOnlySet<CardSubtype> TypesOf(Permanent creature)
    {
        if (!_types.TryGetValue(creature, out var types))
            _types.Add(creature, types = creature.GetEffectiveSubtypes());
        return types;
    }
}
