using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class HandRedrawTargets() : TargetChoice(170, strategy: 40)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
        => HandRedrawPolicy.Pick(game, request);
}
