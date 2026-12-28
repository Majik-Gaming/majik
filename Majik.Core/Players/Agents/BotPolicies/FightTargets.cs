using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class FightTargets() : TargetChoice(120, 20)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
        => FightPolicy.Pick(self, request);
}
