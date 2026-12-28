using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class CommittedTargets() : TargetChoice(80, 60)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
    {
        if (!CreatureSacrificeActivationPolicy.TryAim(request, aim, out var targets)) return null;
        aim = null;
        return targets;
    }
}
