using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Rank the public eligible cards across graveyards, including pools filled from the Aura's enchant clause.</summary>
internal sealed class ReanimationTargets() : TargetChoice(145, client: 66, strategy: 45)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
    {
        if (request.Effect is not EffectDef.ReanimateAndAttach || request.CopyRetarget is not null
            || request.LegalCandidates.Count == 0 || GraveyardReturnPolicy.ForTarget(request) is not { } returns)
            return null;
        return [request.LegalCandidates.MaxBy(card => GraveyardReturnPolicy.Value(returns, card, self))!];
    }
}
