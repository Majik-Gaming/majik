using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class OptionalOtherPermanentTargets() : TargetChoice(150)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
        => OptionalOtherPermanentTargetPolicy.Pick(game, request);
}
