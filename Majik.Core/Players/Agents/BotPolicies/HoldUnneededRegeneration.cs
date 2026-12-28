using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class HoldUnneededRegeneration() : CastHold(85, 85)
{
    internal override bool Holds(ref CastHoldQuestion cast)
    {
        if (cast.Definition is not { Effect: EffectDef.Regenerate regeneration } spell) return false;
        var game = cast.Game;
        if (regeneration.Who is Affected.Target && spell.TargetRequests is [var target])
            return !TargetEvaluator
                .Candidates(target.Spec, game, new TargetChooser(cast.Self, cast.Card))
                .Any(candidate => regeneration.InstructionTargetValue(game, candidate) is > 0);
        return regeneration.Who is Affected.Each && regeneration.InstructionValue(game, cast.Card, givesUp: null) == 0;
    }
}
