using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Rules;

namespace Majik.Core.Players.Agents;

internal static class CumulativeUpkeepPolicy
{
    internal static bool ShouldPay(PaymentOffer offer, int mana, int life, bool hasOther)
    {
        var payer = offer.Payer;
        if (offer.AtStake is not Permanent permanent || permanent.Controller != payer || LifePayment.IsLethal(payer, life))
            return false;
        // The leaves trigger uses the permanent's controller just before it leaves (CR 603.10a, 603.3a).
        if (LosesOnDeparture(permanent, payer)) return true;

        var discards = offer.OtherCosts switch
        {
            [DiscardCardsCost many] => many.CardCount,
            [DiscardFilteredCost filtered] => filtered.Selection.Count,
            [IChooseCardToDiscardCost] => 1,
            _ => 0,
        };
        if (discards == 0)
        {
            // The usual low-life caution can give up an immediate winning attack for a small life payment.
            if (hasOther && mana == 0 && offer.OtherCosts is [PayLifeCost] && payer.Game is { } game
                && BlockLegality.CanAttack(permanent, out _)
                && SacrificeGain.OpenAttack(permanent,
                    new GameContext(payer, game.Players, payer, game.TurnNumber, game.CurrentStep, game.Services.Stack)) >= SacrificeGain.Win)
                hasOther = false;

            return KeepPermanentPolicy.ShouldPay(offer, mana, 0, 0, hasOther)
                && life <= PaymentOfferPolicy.ManaValue(permanent) + 1;
        }

        var hand = payer.Zones.Hand.Count;
        var worth = PaymentOfferPolicy.ManaValue(permanent);
        return hand >= discards && discards + mana <= worth + 1;
    }

    private static bool LosesOnDeparture(Permanent permanent, Player payer) =>
        permanent.Abilities.OfType<TriggeredAbility>().Any(ability => ability.IsActiveFace()
            && ability.Definition is { When: TriggerDef.LeavesSelf, If: null, Optional: false, Effect: EffectDef.LoseLife loss }
            && LifePayment.IsLethal(payer, loss.ControllerLifeThreat)
            && payer.Replacements?.Prohibits(new LifeLossIntent(payer, loss.ControllerLifeThreat)) != true);
}
