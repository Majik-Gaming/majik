using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class InsufficientXTargets() : TargetChoice(10, 40)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
        => request.CountIsX && request.LegalCandidates.Count < request.MinTargets ? [] : null;
}
