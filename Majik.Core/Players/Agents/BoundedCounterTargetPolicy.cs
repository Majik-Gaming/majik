using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;

namespace Majik.Core.Players.Agents;

/// <summary>Choose each worthwhile recipient independently, keeping only the best candidates up to the printed bound.</summary>
internal static class BoundedCounterTargetPolicy
{
    internal static IReadOnlyList<object>? Pick(Player self, TargetRequest request)
    {
        if (request.CopyRetarget is not null || request.MinTargets != 0 || request.MaxTargets > 10
            || request.Effect is not EffectDef.PutCounters
            {
                Who: Affected.Target { Distributive: true, JoinedSource: null } target, Count: > 0,
            } put || !request.ModeIndex.HasValue && target.Slot != (request.PrintedSlot ?? request.RequirementIndex)
            || !PutCountersEffectFamily.IsBoundedCounter(put.Counter)) return null;

        var maximum = Math.Min(request.MaxTargets, request.LegalCandidates.Count);
        if (maximum == 0) return [];
        var picks = new object[maximum];
        Span<int> scores = stackalloc int[maximum];
        var filled = 0;
        foreach (var candidate in request.LegalCandidates)
        {
            if (candidate is not Permanent permanent) continue;
            var holderValue = CounterWords.HolderValue(permanent, put.Counter, firstKeyword: true);
            if ((permanent.Controller == self ? holderValue : -holderValue) <= 0) continue;
            var score = permanent.IsAttackingOrBlocking() ? 3 : BlockLegality.CanAttack(permanent, out _) ? 2 : 1;
            var at = filled;
            while (at > 0 && scores[at - 1] < score) at--;
            if (at == maximum) continue;
            if (filled < maximum) filled++;
            Array.Copy(picks, at, picks, at + 1, filled - at - 1);
            scores.Slice(at, filled - at - 1).CopyTo(scores[(at + 1)..]);
            picks[at] = permanent;
            scores[at] = score;
        }
        return new ArraySegment<object>(picks, 0, filled);
    }
}
