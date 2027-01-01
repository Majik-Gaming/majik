using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Rules;
using Majik.Core.Effects;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class HoldTurnDamagePrevention() : CastHold(86, 86)
{
    // The spell costs a card, so it waits for a hit the size of a cheap burn spell's. A lethal one is worth far more.
    private const int LeastWorth = 3;

    internal override bool Holds(ref CastHoldQuestion cast)
    {
        if (cast.Definition is { Effect: { } effect } && TargetEffect.IsPreventionProhibition(effect))
        {
            var bus = cast.Self.Replacements;
            var self = cast.Self;
            // CR 615.12. Ending the bot's own prevention gains nothing.
            return bus is null || !bus.HasStandingDamagePrevention(besides: self) && !bus.HasFiniteDamageShield()
                && !ContextOpponents.Of(cast.Game.AllPlayers, self).SelectMany(static seat => seat.Zones.Battlefield.CardsView)
                    .OfType<Permanent>().Any(static permanent => permanent.IsPresentOnBattlefield
                        && (Protection.HasProtection(permanent) || ShieldCounter.Protects(permanent)));
        }
        var spell = cast.Definition;
        // One that also draws replaces itself (CR 608.2c), so any harm it stops is worth the cast. Life or an untap of any
        // number beside the shield is not worth spending it early: its damage is what it is held for.
        var shield = spell?.Effect as EffectDef.PreventAllDamageThisTurn;
        var least = LeastWorth;
        if (spell?.Effect is EffectDef.Instructions joined && Joined(joined.Steps) is { } found)
            (shield, least) = found;
        if (shield is null) return false;
        var game = cast.Game;
        var card = cast.Card;
        if (spell!.TargetRequests is [var target])
            return !TargetEvaluator.Candidates(target.Spec, game, new TargetChooser(cast.Self, card))
                .Any(candidate => TurnDamageWorth.For(game, shield, card, candidate) >= least);
        return TurnDamageWorth.For(game, shield, card, null) < least;
    }

    // One shield joined only with what waits for its damage, and the least it is cast for; null for any other
    // instructions. Two shields have a target each and are worth what they stop together, which this rule does not judge.
    private static (EffectDef.PreventAllDamageThisTurn Shield, int Least)? Joined(Seq<EffectDef> steps)
    {
        EffectDef.PreventAllDamageThisTurn? shield = null;
        var least = LeastWorth;
        for (var i = 0; i < steps.Count; i++)
        {
            var step = steps[i];
            if (!step.WaitsForTurnDamage) return null;
            if (step is EffectDef.Draw) least = 1;
            else if (step is EffectDef.PreventAllDamageThisTurn found)
            {
                if (shield is not null) return null;
                shield = found;
            }
        }
        return shield is null ? null : (shield, least);
    }
}
