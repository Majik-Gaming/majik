using System.Numerics;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Players;

namespace Majik.Core.Rules;

/// <summary>"The number of card types among cards in ..." (CR 205.2, 109.3), as a factory's hand-written effect counts
/// it. A definition counts it with a layer <see cref="Layers.Quantity"/>.</summary>
public static class CardTypeCount
{
    internal static bool HasDelirium(Player player) => Distinct(player.Zones.Graveyard.CardsView) >= 4;

    public static int Distinct(IEnumerable<ICard> cards)
    {
        ArgumentNullException.ThrowIfNull(cards);
        uint types = 0;
        // CR 108.2b, 704.5d: tokens left in the zone until the next state check are not cards.
        foreach (var card in cards)
            if (card is not Permanent { IsToken: true })
                types |= CardTypeRules.Mask(CurrentCharacteristics.Types(card));
        return BitOperations.PopCount(types);
    }
}
