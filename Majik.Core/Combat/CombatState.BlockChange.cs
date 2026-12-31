using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Kind = Majik.Core.Definitions.TriggerDef.BlockEventKind;

namespace Majik.Core.Combat;

public sealed partial class CombatState
{
    /// <summary>CR 509.1h, 509.3c-d. An effect can make an attacker blocked without a blocking creature.</summary>
    internal void MakeBlocked(Permanent attacker)
    {
        if (AttackOf(attacker) is not { } attack || WasBlocked(attack.Attacker)) return;
        Current = _data with { Blocked = _data.Blocked.Add(attack.Attacker) };
        if (!_data.BlockersDeclared) return;
        var triggers = Game.Services.Triggers;
        if (triggers.HasBlockChangeListeners)
            triggers.EvaluateTriggers(new BlockChangeEvent(Kind.BecomesBlocked, attacker, AttackWatched(attack)));
        triggers.EvaluateTriggers(new AttackerBecameBlockedEvent(attack.Attacker));
    }

    private void WatchBlockDeclaration(List<(Permanent Blocker, Permanent Attacker)> added)
    {
        var triggers = Game.Services.Triggers;
        if (!triggers.HasBlockChangeListeners) return;

        var byBlocker = new Dictionary<Permanent, List<Permanent>>();
        var byAttacker = new Dictionary<Permanent, List<Permanent>>();
        foreach (var (blocker, attacker) in added)
        {
            if (!byBlocker.TryGetValue(blocker, out var attackers)) byBlocker.Add(blocker, attackers = []);
            attackers.Add(attacker);
            if (!byAttacker.TryGetValue(attacker, out var blockers)) byAttacker.Add(attacker, blockers = []);
            blockers.Add(blocker);
            triggers.EvaluateTriggers(new BlockChangeEvent(Kind.Blocks, blocker, opposite: attacker));
        }

        foreach (var (blocker, attackers) in byBlocker)
            triggers.EvaluateTriggers(new BlockChangeEvent(Kind.Blocks, blocker, group: attackers));

        foreach (var (record, attacker) in LiveAttacks())
        {
            if (byAttacker.TryGetValue(attacker, out var blockers))
            {
                var attack = AttackWatched(record);
                foreach (var blocker in blockers)
                    triggers.EvaluateTriggers(new BlockChangeEvent(Kind.BecomesBlocked, attacker, attack, opposite: blocker));
                triggers.EvaluateTriggers(new BlockChangeEvent(Kind.BecomesBlocked, attacker, attack, group: blockers));
            }
            else if (!WasBlocked(record.Attacker))
            {
                // CR 509.3g. This also includes an attacker that was put onto the battlefield attacking.
                triggers.EvaluateTriggers(new BlockChangeEvent(Kind.Unblocked, attacker, AttackWatched(record)));
            }
        }
    }

    private void WatchPutBlocking(Permanent attacker, Permanent blocker, bool transition)
    {
        var triggers = Game.Services.Triggers;
        if (!triggers.HasBlockChangeListeners || AttackOf(attacker) is not { } record) return;

        var attack = AttackWatched(record);
        triggers.EvaluateTriggers(new BlockChangeEvent(Kind.BecomesBlocked, attacker, attack, opposite: blocker));
        if (_data.BlockersDeclared)
            triggers.EvaluateTriggers(new BlockChangeEvent(Kind.BecomesBlocked, attacker, attack,
                group: BlockersOf(attacker), transition: transition, added: blocker));
    }

    private TriggeringAttack? AttackWatched(Attack record)
    {
        var defender = DefendingPlayerOf(record.Attacker);
        var attacked = Resolve(record.Target) ?? defender;
        return attacked is null ? null : new TriggeringAttack(defender, attacked,
            record.Target.Permanent) { Attacker = record.Attacker };
    }
}
