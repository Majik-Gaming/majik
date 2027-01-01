using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class ShieldCounterValue() : TargetChoice(77, 57, 57)
{
    internal static bool HasShield(Permanent permanent) => permanent.Counters.Count(CounterType.Shield) > 0;

    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
    {
        if (!TargetEffect.OfRequest(game, self, request).AddsShield) return null;
        var picks = request.LegalCandidates.OfType<Permanent>().Where(permanent => permanent.Controller == self)
            .OrderByDescending(permanent => (double)SacrificeTradePolicy.GiveUpValue(permanent)
                / (1 + permanent.Counters.Count(CounterType.Shield)))
            .Take(request.MaxTargets).ToArray<object>();
        return picks.Length >= request.MinTargets && picks.Length > 0 ? picks : null;
    }
}
