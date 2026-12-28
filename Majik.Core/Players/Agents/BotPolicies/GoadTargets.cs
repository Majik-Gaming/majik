using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class GoadTargets() : TargetChoice(20, strategy: 90)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
        => GoadTargetPolicy.Pick(game, self, request);
}
