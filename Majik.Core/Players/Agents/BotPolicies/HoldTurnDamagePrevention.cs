using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>The spell costs a card, so it waits until it stops at least a card's worth. A lethal hit is worth far more.</summary>
internal sealed class HoldTurnDamagePrevention() : CastHold(86, 86)
{
    internal override bool Holds(ref CastHoldQuestion cast)
    {
        if (cast.Definition is not { Effect: EffectDef.PreventAllDamageThisTurn shield } spell) return false;
        var game = cast.Game;
        var card = cast.Card;
        if (spell.TargetRequests is [var target])
            return !TargetEvaluator.Candidates(target.Spec, game, new TargetChooser(cast.Self, card))
                .Any(candidate => TurnDamageWorth.For(game, shield, card, candidate) >= CreatureSacrificeActivationPolicy.PointsPerCard);
        return TurnDamageWorth.For(game, shield, card, null) < CreatureSacrificeActivationPolicy.PointsPerCard;
    }
}
