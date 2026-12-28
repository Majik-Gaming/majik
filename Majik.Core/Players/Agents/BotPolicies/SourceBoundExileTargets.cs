using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class SourceBoundExileTargets() : TargetChoice(0, ranked: 10)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
        => ranked is null ? null : SourceBoundExileTargetPolicy.TakeOptionalOpponents(game, request, ranked);
}
