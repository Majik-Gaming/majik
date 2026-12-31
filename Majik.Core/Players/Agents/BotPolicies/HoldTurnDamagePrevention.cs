using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class HoldTurnDamagePrevention() : CastHold(86, 86)
{
    internal override bool Holds(ref CastHoldQuestion cast)
    {
        if (cast.Definition is not { Effect: EffectDef.PreventAllDamageThisTurn shield } spell) return false;
        var game = cast.Game;
        var card = cast.Card;
        if (spell.TargetRequests is [var target])
            return !TargetEvaluator.Candidates(target.Spec, game, new TargetChooser(cast.Self, card))
                .Any(candidate => TurnDamageWorth.For(game, shield, card, candidate) > 0);
        return TurnDamageWorth.For(game, shield, card, null) <= 0;
    }
}
