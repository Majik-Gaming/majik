using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class AttackEquipmentTargets() : TargetChoice(60, client: 61, strategy: 120)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
        => AttackRewardPolicy.HostForEquip(game, request) is { } attacker
            && (request is not AttachmentTargetRequest { Source: var source }
                || AttachmentWorth.Move(game, self, source, attacker) > 0) ? [attacker] : null;
}
