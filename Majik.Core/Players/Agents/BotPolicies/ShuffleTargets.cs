using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class ShuffleTargets() : TargetChoice(160, strategy: 30)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
        => ShuffleTargetPolicy.Pick(game, self, request);
}
