using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class AttackReselectionTargets() : TargetChoice(100, 50)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
        => AttackReselectionPolicy.TryAim(game, request, out var targets) ? targets : null;
}
