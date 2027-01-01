using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class HoldUnneededDamageShield() : CastHold(85, 85)
{
    internal override bool Holds(ref CastHoldQuestion cast)
    {
        var game = cast.Game;
        if (cast.Definition is { Effect: EffectDef.PreventDividedDamage divided } pool
            && pool.TargetRequests is [var shared])
            return PreventionDivision.Targets(game, TargetEvaluator.Candidates(shared.Spec, game,
                new TargetChooser(cast.Self, cast.Card)), divided.Division.TotalFor(cast.Self)).Count == 0;
        if (cast.Definition is not { Effect: EffectDef.PreventDamage shield } spell) return false;
        if (shield.Recipient is Affected.Target or Affected.SharingAColor && spell.TargetRequests is [var target])
            return !TargetEvaluator.Candidates(target.Spec, game, new TargetChooser(cast.Self, cast.Card))
                .Any(candidate => DamageShieldWorth.ForTarget(game, shield, candidate) > 0);
        return shield.InstructionValue(game, cast.Card, givesUp: null) <= 0;
    }
}
