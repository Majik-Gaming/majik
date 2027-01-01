using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class BorrowedCreatureTargets() : TargetChoice(77, 58)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
    {
        if (request.Effect is not { } effect
            || BorrowedCreaturePolicy.ControlOf(effect)?.TargetSlot is not { } slot
            || slot != (request.PrintedSlot ?? request.RequirementIndex)) return null;
        return request.LegalCandidates
            .Select(candidate => (Candidate: candidate, Value: BorrowedCreaturePolicy.Worth(candidate, self, effect)))
            .OrderByDescending(choice => choice.Value)
            .Where((choice, index) => index < request.MinTargets || choice.Value > 0 && request.MinTargets == 0)
            .Take(request.MinTargets == 0 ? request.MaxTargets : request.MinTargets)
            .Select(choice => choice.Candidate).ToArray();
    }
}
