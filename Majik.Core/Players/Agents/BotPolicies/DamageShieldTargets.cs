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
            effect = joined.Steps.FirstOrDefault(step =>
                step is EffectDef.PreventDamage or EffectDef.PreventAllDamageThisTurn && step.JoinedTargetSlot == slot);
        if (effect is EffectDef.PreventAllDamageThisTurn turn && turn.JoinedTargetSlot == slot && request.MaxTargets > 0)
            return TurnTargets(game, request, turn);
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

    private static IReadOnlyList<object>? TurnTargets(GameContext game, TargetRequest request, EffectDef.PreventAllDamageThisTurn shield)
    {
        var ranked = request.LegalCandidates.Select(candidate => (Candidate: candidate, Score: shield.InstructionTargetValue(game, candidate) ?? 0))
            .OrderByDescending(pick => pick.Score).Take(request.MaxTargets).ToArray();
        if (ranked is not [{ Score: > 0 }, ..]) return request.MinTargets == 0 ? [] : null;
        var count = Math.Max(request.MinTargets, ranked.Count(pick => pick.Score > 0));
        return ranked.Take(count).Select(pick => pick.Candidate).ToArray();
    }
}
