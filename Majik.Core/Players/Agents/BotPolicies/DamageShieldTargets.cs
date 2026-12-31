using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class DamageShieldTargets() : TargetChoice(86, 66, 66)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
    {
        var (effect, _) = TargetEffect.InstructionOf(request.Effect, request, request.RequirementIndex);
        if (effect is not EffectDef.PreventDamage shield || request.MaxTargets != 1) return null;

        object? best = null;
        var score = 0;
        foreach (var candidate in request.LegalCandidates)
        {
            var value = DamageShieldWorth.For(game, shield, candidate);
            if (value <= score) continue;
            best = candidate;
            score = value;
        }
        return best is not null ? [best] : null;
    }
}
