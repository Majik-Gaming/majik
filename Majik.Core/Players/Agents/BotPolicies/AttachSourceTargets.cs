using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class AttachSourceTargets() : TargetChoice(61, client: 63, strategy: 121)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
    {
        if (request.AttachmentSource is not { } source || request.Effect is not EffectDef.AttachSource) return null;
        Permanent? best = null;
        var bestValue = int.MinValue;
        foreach (var candidate in request.LegalCandidates.OfType<Permanent>())
        {
            var value = AttachmentWorth.Move(game, self, source, candidate);
            if (value <= bestValue) continue;
            bestValue = value;
            best = candidate;
        }
        if (request.MinTargets == 0 && bestValue <= 0) return [];
        return best is null ? null : [best];
    }
}
