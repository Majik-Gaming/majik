using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;

namespace Majik.Core.Players.Agents;

/// <summary>How both bots answer a growing upkeep price (CR 702.24a), order several of them, and whether they cast the
/// permanent at all. They pay to avoid losing the game and for an attack that ends it. Otherwise the permanent must be worth
/// the price, and a life price may not open an attack that kills.</summary>
internal static class CumulativeUpkeepPolicy
{
    internal static bool ShouldPay(PaymentOffer offer, int mana, int life, bool hasOther)
    {
        var payer = offer.Payer;
        if (offer.AtStake is not Permanent permanent || permanent.Controller != payer || LifePayment.IsLethal(payer, life))
            return false;
        // The leaves trigger uses the permanent's controller just before it leaves (CR 603.10a, 603.3a).
        if (LosesOnDeparture(permanent, payer) || WinsThisTurn(permanent, offer)) return true;

        var discards = offer.OtherCosts switch
        {
            [DiscardCardsCost many] => many.CardCount,
            [DiscardFilteredCost filtered] => filtered.Selection.Count,
            [IChooseCardToDiscardCost] => 1,
            _ => 0,
        };
        if (discards == 0)
        {
            if (life > 0)
            {
                if (!CanSpareLife(payer, life)) return false;
                hasOther = offer.OtherCosts.Any(part => part is not PayLifeCost);
            }
            return KeepPermanentPolicy.ShouldPay(offer, mana, 0, 0, hasOther)
                && life <= PaymentOfferPolicy.ManaValue(permanent) + 1;
        }

        var hand = payer.Zones.Hand.Count;
        var worth = PaymentOfferPolicy.ManaValue(permanent);
        return hand >= discards && discards + mana <= worth + 1;
    }

    /// <summary>Whether <paramref name="card"/> would be gone at its first upkeep: the bot hasn't got, or wouldn't give, what
    /// one age counter asks for beside the mana (CR 118.3, 702.24a). It may still block for a bot that would otherwise die.</summary>
    internal static bool CannotBeKept(GameContext game, ICard card)
    {
        if (card is not Permanent { Definition.Faces: [var face, ..] }) return false;
        foreach (var ability in face.Abilities)
        {
            if (ability is not TriggeredAbilityDef { Effect: EffectDef.CumulativeUpkeep upkeep }) continue;
            var binding = new CostContext(card, game.Self) { Resolving = true };
            foreach (var part in upkeep.Price)
                if (part.BindRepeatedUpkeep(binding, 1).Other is { } other
                    && !(other is PayLifeCost life ? CanSpareLife(game.Self, life.Amount) : other.CanPay(game.Self)))
                    return !SacrificeSituation.FacesALethalAttack(game.Self, game.AllPlayers);
        }
        return false;
    }

    /// <summary>What the next price of <paramref name="bearer"/> keeps for each mana, for ordering several upkeeps that the
    /// same lands pay for. One whose departure loses the game comes before every other. Null when it asks for no mana.</summary>
    internal static double? WorthPerMana(EffectDef.CumulativeUpkeep upkeep, Permanent bearer)
    {
        var mana = upkeep.Price.OfType<CostDef.Mana>().Sum(part => ManaCost.Parse(part.Cost).CheapestTotal);
        if (mana == 0) return null;
        double worth = bearer.Controller is { } payer && LosesOnDeparture(bearer, payer)
            ? SacrificeGain.Win : SacrificeTradePolicy.GiveUpValue(bearer);
        return worth / (mana * (bearer.Counters.Count(CounterType.Age) + 1));
    }

    // Low on life, one upkeep may take a third of what is left.
    private static bool CanSpareLife(Player payer, int life) =>
        !LifePayment.IsLethal(payer, life) && !OpensALethalAttack(payer, life)
        && (!PaymentOfferPolicy.LowAfterLoss(payer, life) || LifePayment.CanPay(payer, 3 * life));

    // An attack that ends the game now is worth every price that leaves the attacker on the battlefield.
    private static bool WinsThisTurn(Permanent permanent, PaymentOffer offer)
    {
        var payer = offer.Payer;
        return payer.Game is { } game && BlockLegality.CanAttack(permanent, out _)
            && !offer.OtherCosts.OfType<SacrificeFilteredCost>().Any(price =>
                price.EligiblePermanents(payer).Take(price.SacrificeCount).Contains(permanent))
            && SacrificeGain.OpenAttack(permanent,
                new GameContext(payer, game.Players, payer, game.TurnNumber, game.CurrentStep, game.Services.Stack)) >= SacrificeGain.Win;
    }

    private static bool LosesOnDeparture(Permanent permanent, Player payer) =>
        permanent.Abilities.OfType<TriggeredAbility>().Any(ability => ability.IsActiveFace()
            && ability.Definition is { When: TriggerDef.LeavesSelf, If: null, Optional: false, Effect: EffectDef.LoseLife loss }
            && (LifePayment.IsLethal(payer, loss.ControllerLifeThreat) || OpensALethalAttack(payer, loss.ControllerLifeThreat))
            && payer.Replacements?.Prohibits(new LifeLossIntent(payer, loss.ControllerLifeThreat)) != true);

    private static bool OpensALethalAttack(Player payer, int life) =>
        payer.Game is { } game && life > 0 && SacrificeSituation.LifeOpensALethalAttack(payer, game.Players, life, answered: 0);
}
