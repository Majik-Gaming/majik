using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class HoldUnneededDamageShield() : CastHold(85, 85)
{
    internal override bool Holds(ref CastHoldQuestion cast)
    {
        if (cast.Definition is not { Effect: EffectDef.PreventDamage shield } spell) return false;
        var game = cast.Game;
        if (shield.Recipient is Affected.Target && spell.TargetRequests is [var target])
            return !TargetEvaluator.Candidates(target.Spec, game, new TargetChooser(cast.Self, cast.Card))
                .Any(candidate => DamageShieldWorth.For(game, shield, candidate) > 0);
        return shield.InstructionValue(game, cast.Card, givesUp: null) <= 0;
    }
}
