using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class BorrowedCreatureTargets() : TargetChoice(190)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
        => request.Effect is { } borrowing && borrowing.DescribeBorrowedTarget() == request.RequirementIndex
            ? Rank(request, self, borrowing)
            : null;

    private static IReadOnlyList<object> Rank(TargetRequest request, Player self, EffectDef borrowing) =>
        request.LegalCandidates.OrderByDescending(candidate => BorrowedCreaturePolicy.Worth(candidate, self, borrowing))
            .Take(request.MinTargets).ToArray();
}
