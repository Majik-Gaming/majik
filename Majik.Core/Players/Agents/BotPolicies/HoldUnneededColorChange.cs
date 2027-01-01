using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class HoldUnneededColorChange() : CastHold(111, 111, 111)
{
    internal override bool Holds(ref CastHoldQuestion cast)
    {
        if (cast.Definition is not { } spell || spell.TargetRequests is not [var target]) return false;
        if (spell.Effect is not { } effect) return false;
        // A color beside a change until end of turn is judged with that change (TurnChangePolicy).
        if (!ColorChangeWorth.ChangesColors(effect) || ColorChangeWorth.BesideColor(effect) is not null
            || effect is EffectDef.Instructions steps && !SequenceWorth.Supports(steps)) return false;
        var (game, card) = (cast.Game, cast.Card);
        if (target.Spec.Min == 0 && effect is EffectDef.Instructions optional && SequenceWorth.Of(optional, game, card, null) > 0)
            return false;
        var chooser = new TargetChooser(cast.Self, card, SourceIsSpell: true);
        var candidates = TargetEvaluator.Candidates(target.Spec, game, chooser);
        if (effect is EffectDef.ChangeColors change)
            return ColorChangeWorth.BestTargets(game, change, candidates, target.Spec.Max).Value <= 0;
        foreach (var candidate in candidates)
        {
            var worth = effect is EffectDef.Instructions joined ? SequenceWorth.Of(joined, game, card, candidate)
                : effect.InstructionTargetValue(game, candidate);
            if (worth > 0) return false;
        }
        return true;
    }

}
