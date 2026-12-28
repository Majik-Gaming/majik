using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Zones;

namespace Majik.Core.Combat;

/// <summary>Projects mandatory per-attacker turn changes from public battlefield information.</summary>
public sealed class AttackerPumpForecast
{
    private readonly int _counted;
    private readonly int _power;
    private readonly int _toughness;
    private readonly Dictionary<Permanent, IReadOnlySet<CardSubtype>> _types = [];

    private AttackerPumpForecast(int counted, int power, int toughness)
    {
        _counted = counted;
        _power = power;
        _toughness = toughness;
    }

    public static AttackerPumpForecast? For(Player controller)
    {
        var counted = 0;
        var power = 0;
        var toughness = 0;
        // The registered combat triggers, not the board: a game without one of these pays for an empty list.
        if (controller.Game?.Services.Triggers.CombatForecastTriggers is not { Count: > 0 } triggers) return null;
        for (var i = 0; i < triggers.Count; i++)
        {
            var trigger = triggers[i];
            if (trigger.Definition is not { } frame || AttackerPump.Of(frame) is not { } pump
                || trigger.Source is not Permanent { IsPresentOnBattlefield: true } source
                || !ReferenceEquals(source.Controller, controller) || !trigger.IsActiveFace()) continue;
            if (pump.Power is QuantityDef.OtherAttackingCreaturesSharingType) counted++;
            else power += pump.Power.Printed.GetValueOrDefault();
            toughness += pump.Toughness.Printed.GetValueOrDefault();
        }
        return counted == 0 && power == 0 && toughness == 0 ? null : new(counted, power, toughness);
    }

    public Dictionary<Permanent, (int Damage, int Toughness)> Project(IReadOnlyList<Permanent> attackers)
    {
        var stats = new Dictionary<Permanent, (int, int)>(attackers.Count);
        foreach (var attacker in attackers)
        {
            var power = _power;
            if (_counted != 0)
            {
                var types = TypesOf(attacker);
                foreach (var peer in attackers)
                    if (peer != attacker && CreatureTypes.Share(types, TypesOf(peer)))
                        power += _counted;
            }
            var toughness = attacker.GetEffectiveToughness() + _toughness;
            var damage = attacker.ActiveEffects?.AssignsByToughness(attacker) == true
                ? toughness : attacker.GetEffectivePower() + power;
            stats.Add(attacker, (Math.Max(0, damage), toughness));
        }
        return stats;
    }

    /// <summary>What the attack deals unblocked with the bonuses, across both strikes (CR 510.4, 702.4b).</summary>
    public int UnblockedDamage(IReadOnlyList<Permanent> attackers)
    {
        var total = 0;
        foreach (var (attacker, stats) in Project(attackers)) total += BothStrikes(attacker, stats.Damage);
        return total;
    }

    /// <summary><see cref="CombatDamageAssignment.EstimateUnblockedDamage"/> of a creature <paramref name="boosted"/>
    /// may hold with its projected damage.</summary>
    public static int UnblockedDamage(Permanent attacker, IReadOnlyDictionary<Permanent, (int Damage, int Toughness)>? boosted) =>
        boosted is not null && boosted.TryGetValue(attacker, out var stats)
            ? BothStrikes(attacker, stats.Damage) : CombatDamageAssignment.EstimateUnblockedDamage(attacker);

    private static int BothStrikes(Permanent attacker, int damage) =>
        CombatAbilities.HasDoubleStrike(attacker) ? damage * 2 : damage;

    private IReadOnlySet<CardSubtype> TypesOf(Permanent creature)
    {
        if (!_types.TryGetValue(creature, out var types))
            _types.Add(creature, types = creature.GetEffectiveSubtypes());
        return types;
    }
}
