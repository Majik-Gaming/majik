using Majik.Core.Cards;
using Majik.Core.Players.Agents;

namespace Majik.Bot.Combat;

/// <summary>
/// Per-decision memo over <see cref="Majik.Core.Combat.BlockLegality.CanBlock"/>.
/// The minimax pass re-queries the same (blocker, attacker) pairs across
/// thousands of assignments; CanBlock does string-based ability lookups, so
/// cache by InstanceId pair. Scope one instance per FindBestAttackPlan call —
/// legality is stable within a single decision.
/// </summary>
internal sealed class BlockLegalityMemo
{
    private readonly Dictionary<(Guid blocker, Guid attacker), bool> _memo = new();

    internal StaticCombatPolicy.Projection? Combat { get; private set; }

    private object? _pairKey;

    internal void Project(StaticCombatPolicy.Projection? combat)
    {
        if (!ReferenceEquals(combat?.PairKey, _pairKey)) _memo.Clear();
        _pairKey = combat?.PairKey;
        Combat = combat;
    }

    public bool CanBlock(Permanent blocker, Permanent attacker)
    {
        var key = (blocker.InstanceId, attacker.InstanceId);
        if (!_memo.TryGetValue(key, out var ok))
        {
            ok = Combat?.CanBlock(blocker, attacker, null) ?? Majik.Core.Combat.BlockLegality.CanBlock(blocker, attacker, null);
            _memo[key] = ok;
        }
        return ok;
    }
}
