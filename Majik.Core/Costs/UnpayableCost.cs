using Majik.Core.Cards;

namespace Majik.Core.Costs;

/// <summary>
/// CR 118.6 — a mana cost with no mana symbols can't be paid, and neither can a
/// cost based on it. The one judge of it, asked when a spell is proposed
/// (CR 601.2a, 601.3), so what is offered and what is cast agree.
/// </summary>
internal static class UnpayableCost
{
    /// <summary>
    /// Whether casting <paramref name="card"/> this way would ask for a cost
    /// that can't be paid: the way charges the card's own mana cost and the
    /// card has none. <paramref name="way"/> null is a cast for the mana cost.
    /// Any other alternative cost may be paid (CR 118.6a, 118.9), and an
    /// increase leaves an unpayable cost unpayable (CR 118.6a).
    /// </summary>
    public static bool Applies(ICard card, IAlternativeCost? way) =>
        (way is null || way.ChargesItsManaCost(card))
        && card is Card { ManaCost: var printed }
        && string.IsNullOrWhiteSpace(printed);
}
