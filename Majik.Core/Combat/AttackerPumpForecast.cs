using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Targeting;

namespace Majik.Core.Combat;

/// <summary>Projects mandatory per-attacker turn changes from public battlefield information.</summary>
public sealed class AttackerPumpForecast
{
    private readonly int _counted;
    private readonly int _power;
    private readonly int _commanderCounters;
    private readonly int _toughness;
    private readonly Dictionary<Permanent, IReadOnlySet<CardSubtype>> _types = [];

    private AttackerPumpForecast(int counted, int power, int toughness, int commanderCounters)
    {
        _counted = counted;
        _power = power;
        _toughness = toughness;
        _commanderCounters = commanderCounters;
    }

    public static AttackerPumpForecast? For(Player controller)
    {
        var counted = 0;
        var power = 0;
        var toughness = 0;
        var commanderCounters = 0;
        // The registered combat triggers, not the board: a game without one of these pays for an empty list.
        if (controller.Game?.Services.Triggers.CombatForecastTriggers is not { Count: > 0 } triggers) return null;
        for (var i = 0; i < triggers.Count; i++)
        {
            var trigger = triggers[i];
            if (trigger.Definition is not { } frame) continue;
            var pump = AttackerPump.Of(frame);
            var counters = pump is null ? CommanderCounter(frame) : 0;
            if ((pump is null && counters == 0)
                || trigger.Source is not Permanent { IsPresentOnBattlefield: true } source
                || !ReferenceEquals(source.Controller, controller) || !trigger.IsActiveFace()) continue;
            if (pump is null)
            {
                if (source.EffectiveAbilities.Contains(trigger)) commanderCounters += counters;
                continue;
            }
            if (pump.Power is QuantityDef.OtherAttackingCreaturesSharingType) counted++;
            else power += pump.Power.Printed.GetValueOrDefault();
            toughness += pump.Toughness.Printed.GetValueOrDefault();
        }
        return counted == 0 && power == 0 && toughness == 0 && commanderCounters == 0
            ? null : new(counted, power, toughness, commanderCounters);
    }

    // Use the public designation to project the counter before blocks. Revealing the land is then resolved by the game.
    private static int CommanderCounter(TriggeredAbilityDef frame) => frame is
    {
        If: null,
        When: TriggerDef.WatchedEntersOrAttacks { Whose: TriggerPlayer.You, What: ObjectFilter.IsCommander },
        Effect: EffectDef.Sequence
        {
            Steps: [EffectDef.PutCounters { Who: Affected.TriggeringPermanent, Count: > 0 and var count } put, EffectDef.RevealFirstLandTapped],
        },
    } && put.Counter == CounterType.PlusOnePlusOne ? count : 0;

    public Dictionary<Permanent, (int Damage, int Toughness)> Project(IReadOnlyList<Permanent> attackers)
    {
        var stats = new Dictionary<Permanent, (int, int)>(attackers.Count);
        foreach (var attacker in attackers)
        {
            var counters = _commanderCounters != 0 && attacker.Controller?.Game?.Commanders.IsCommander(attacker) == true
                ? _commanderCounters : 0;
            var power = _power + counters;
            if (_counted != 0)
            {
                var types = TypesOf(attacker);
                foreach (var peer in attackers)
                    if (peer != attacker && CreatureTypes.Share(types, TypesOf(peer)))
                        power += _counted;
            }
            var toughness = attacker.GetEffectiveToughness() + _toughness + counters;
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
