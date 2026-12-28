using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class SecondRemovalTarget() : TargetChoice(130, 30)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request, ref object? aim)
        => CastJudge.ChooseSecondRemovalTarget(game, request);
}
