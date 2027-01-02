using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>A lasting shrink can remove a creature outright. A mandatory target may be friendly (CR 603.3d, 704.5f–g).</summary>
internal sealed class ShrinkCounterTargets() : TargetChoice(87, 70, 70)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
    {
        if (request.MaxTargets != 1 || request.LegalCandidates is not [Permanent, ..]) return null;
        var (effect, slot) = TargetEffect.PlayerInstruction(game, request);
        if (effect is not EffectDef.PutCounters { Who: Affected.Target { JoinedSource: null } recipient } placement
            || placement.Counter != CounterType.MinusOneMinusOne || recipient.Slot != slot) return null;

        Permanent? best = null;
        var bestValue = int.MinValue;
        foreach (var candidate in request.LegalCandidates)
        {
            if (candidate is not Permanent permanent) continue;
            var value = CounterPlacementWorth.Project(permanent, self, placement, directTarget: true);
            if (value <= bestValue) continue;
            best = permanent;
            bestValue = value;
        }
        return best is null ? null : request.MinTargets == 0 && bestValue <= 0 ? [] : [best];
    }
}
