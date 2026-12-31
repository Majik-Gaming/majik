using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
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
            return bus is null || !bus.HasStandingDamagePrevention() && !bus.HasFiniteDamageShield()
                && !cast.Game.AllPlayers.SelectMany(static seat => seat.Zones.Battlefield.CardsView)
                    .OfType<Permanent>().Any(static permanent => permanent.IsPresentOnBattlefield
                        && permanent.EffectiveAbilities.Any(static ability => ability is ProtectionAbility));
        }
        if (cast.Definition is not { Effect: EffectDef.PreventAllDamageThisTurn shield } spell) return false;
        var game = cast.Game;
        var card = cast.Card;
        if (spell.TargetRequests is [var target])
            return !TargetEvaluator.Candidates(target.Spec, game, new TargetChooser(cast.Self, card))
                .Any(candidate => TurnDamageWorth.For(game, shield, card, candidate) >= LeastWorth);
        return TurnDamageWorth.For(game, shield, card, null) < LeastWorth;
    }
}
