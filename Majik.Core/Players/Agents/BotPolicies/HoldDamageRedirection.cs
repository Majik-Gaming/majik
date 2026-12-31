using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class HoldDamageRedirection() : CastHold(87, 87)
{
    internal override bool Holds(ref CastHoldQuestion cast)
    {
        if (cast.Definition is not { Effect: EffectDef.RedirectDamage redirect } spell) return false;
        var game = cast.Game;
        var card = cast.Card;
        if (spell.TargetRequests is [var request])
            return !TargetEvaluator.Candidates(request.Spec, game, new TargetChooser(cast.Self, card))
                .Any(candidate => DamageRedirectTargets.Value(game, redirect, card, candidate) >= 3);
        return DamageRedirectTargets.Value(game, redirect, card) < 3;
    }
}
