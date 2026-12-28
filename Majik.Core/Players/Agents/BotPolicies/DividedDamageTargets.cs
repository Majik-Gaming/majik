using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class DividedDamageTargets() : TargetChoice(70, strategy: 80)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
        => DividedDamagePolicy.Pick(self, request);
}
