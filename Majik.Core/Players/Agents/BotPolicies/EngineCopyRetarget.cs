using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class EngineCopyRetarget() : TargetChoice(180)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request, ref object? aim)
        => request.CopyRetarget is { } copy ? EngineTargetRanking.Retarget(game, request, copy) : null;
}
