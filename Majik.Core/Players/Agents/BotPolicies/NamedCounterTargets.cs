using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class NamedCounterTargets() : TargetChoice(90, strategy: 100)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
        => NamedCounterTargetPolicy.Pick(self, request);
}
