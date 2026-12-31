using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class AttackRewardCastTargets() : TargetChoice(200, strategy: 110)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
        => (AttachmentWorth.HostForHitAura(game, self, request) ?? (object?)AttackRewardPolicy.HostForCast(game, self, request)) is { } host ? [host] : null;
}
