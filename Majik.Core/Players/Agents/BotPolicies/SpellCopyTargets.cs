using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class SpellCopyTargets() : TargetChoice(50, strategy: 60)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
        => SpellCopyPolicy.Choose(game, request);
}
