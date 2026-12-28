using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class TokenCopyTargets() : TargetChoice(30, strategy: 20)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
        => TokenCopyPolicy.Pick(game, request);
}
