using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class GraveyardExileTargets() : TargetChoice(140, strategy: 10)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
        => GraveyardExileTargetPolicy.Pick(self, request);
}
