using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class SharedInstructionTargets() : TargetChoice(85, 65, 65)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
    {
        if (request.MaxTargets != 1) return null;
        var (effect, _) = TargetEffect.InstructionOf(request.Effect, request, request.RequirementIndex);
        if (request.Effect is EffectDef.Instructions { HasInstructionValue: true } joined) effect = joined;
        else if (request.Effect is null && request.LegalCandidates is [Majik.Core.Cards.Permanent, ..]
            && TargetEffect.PlayerInstruction(game, request).Effect is EffectDef.Instructions bound
            && InstructionWorth.JudgesBoundTarget(bound)) effect = bound;
        else if (request.LegalCandidates is [Player, ..] && effect is null or EffectDef.Sequence)
        {
            var (printed, slot) = TargetEffect.PlayerInstruction(game, request);
            effect = LifeGainRiderPolicy.InstructionFor(printed, slot) ?? effect;
        }
        if (effect is not (EffectDef.LoseLife { Who: LifeLosers.Target } or EffectDef.Regenerate
                or EffectDef.PlayersDiscard { Who: Drawers.Target, UnlessKind: null }
                or EffectDef.Mill { Who: Drawers.Target }
                or EffectDef.GainLife { Who: Drawers.Target }
                or EffectDef.RestrictCombat { HasInstructionValue: true } or EffectDef.PutIntoLibrary
                or EffectDef.GraveyardToLibraryBottom
                or EffectDef.CreateRole
                or EffectDef.Instructions { HasInstructionValue: true }))
            return null;

        object? best = null;
        var bestValue = int.MinValue;
        foreach (var candidate in request.LegalCandidates)
        {
            if (effect.InstructionTargetValue(game, candidate) is not { } value) continue;
            if (!InstructionWorth.Prefers(candidate, value, best, bestValue, effect)) continue;
            best = candidate;
            bestValue = value;
        }
        if (request.MinTargets == 0 && bestValue <= (effect is EffectDef.Instructions optional
                ? SequenceWorth.Of(optional, game, null, null) : 0)) return [];
        return best is null || bestValue == 0 && effect is EffectDef.Regenerate or EffectDef.RestrictCombat ? null : [best];
    }
}
