using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class DamageShieldTargets() : TargetChoice(79, 67, 67)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
    {
        var (effect, slot) = TargetEffect.PlayerInstruction(game, request);
        // The shield may be one step of several ("Prevent ... Draw a card").
        if (effect is EffectDef.Instructions joined)
            effect = joined.Steps.FirstOrDefault(step => step is EffectDef.PreventDamage && step.JoinedTargetSlot == slot);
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
