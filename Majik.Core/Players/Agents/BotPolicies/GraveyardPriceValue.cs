using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>CR 601.2h. A discard for recursion must leave enough mana and useful interaction in hand.</summary>
internal static class GraveyardPriceValue
{
    internal static bool Holds(GameContext game, CastWayDef? way)
    {
        if (way is null) return false;
        var you = game.Self;
        var hand = you.Zones.Hand.CardsView;
        foreach (var part in way.Additions())
        {
            if (part is not CostDef.Discard { Count: 1 } discard) continue;
            if (discard.AsAdditionalCost() is not IChooseCardToDiscardCost cost) continue;
            var eligible = cost.EligibleDiscards(you).ToArray();
            if (eligible.Length == 0) return true;
            var choice = DiscardCostPolicy.Choose(you, eligible, game);
            if (CurrentCharacteristics.HasType(choice, CardType.Land))
            {
                if (!DiscardCostPolicy.IsSurplusLand(you, choice)
                    || game.LandPlayAvailable && hand.Count(c => CurrentCharacteristics.HasType(c, CardType.Land)) == 1)
                    return true;
            }
            else if (hand.Count == 1 && game.SpellDefinitions?.Invoke(choice, you)?.Effect is
                EffectDef.CounterSpell or EffectDef.Destroy or EffectDef.DealDamage)
                return true;
        }
        return false;
    }
}
