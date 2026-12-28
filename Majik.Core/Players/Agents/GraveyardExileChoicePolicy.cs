using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Rules;

namespace Majik.Core.Players.Agents;

/// <summary>Both bots rank publicly visible graveyard cards the same way for a resolving exile.</summary>
internal static class GraveyardExileChoicePolicy
{
    internal static ICard? Choose(IReadOnlyList<ICard> candidates, bool optional, BotIntent intent)
    {
        var storing = optional && intent.HasAny(BotIntent.StoreLinkedCreature);
        if (optional && !storing) return null;

        ICard? best = null;
        var bestValue = (Use: int.MinValue, Mana: int.MinValue);
        foreach (var card in candidates)
        {
            var creature = CurrentCharacteristics.HasType(card, CardType.Creature);
            var usableHere = GraveyardHateActivationPolicy.HasGraveyardAbility(card);
            if (storing && (!creature || usableHere)) continue;

            // The mandatory choice gives up a blank first, then an ordinary reanimation target,
            // then cards that can do something from the graveyard on their own.
            var mana = SpellManaValue.Of(card);
            var value = storing ? (0, mana) : (usableHere ? -2 : creature ? -1 : 0, -mana);
            if (value.CompareTo(bestValue) <= 0) continue;
            best = card;
            bestValue = value;
        }
        return best;
    }
}
