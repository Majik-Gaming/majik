using System.Numerics;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;

namespace Majik.Core.Rules;

/// <summary>"The number of card types among cards in ..." (CR 205.2, 109.3), as a factory's hand-written effect counts
/// it. A definition counts it with a layer <see cref="Layers.Quantity"/>.</summary>
public static class CardTypeCount
{
    public static int Distinct(IEnumerable<ICard> cards)
    {
        ArgumentNullException.ThrowIfNull(cards);
        uint types = 0;
        foreach (var card in cards)
            types |= CardTypeRules.Mask(CurrentCharacteristics.Types(card));
        return BitOperations.PopCount(types);
    }
}
