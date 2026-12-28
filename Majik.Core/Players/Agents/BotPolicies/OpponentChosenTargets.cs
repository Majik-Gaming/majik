using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class OpponentChosenTargets() : TargetChoice(110, 10)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request, ref object? aim)
        => RequiredTargetsPolicy.ChooseForOpponent(game, request);
}
