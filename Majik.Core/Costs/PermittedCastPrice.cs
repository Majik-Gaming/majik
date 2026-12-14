namespace Majik.Core.Costs;

/// <summary>
/// What a permission to cast a card from another zone charges (CR 601.3,
/// 601.2f): a permission to play it from exile, or a flashback an effect gives
/// it in a graveyard. The two differ for a card with no mana cost, which CR
/// 118.6 lets no one pay for.
/// </summary>
public enum PermittedCastPrice
{
    /// <summary>"You may play it": the card's own mana cost, as for any spell
    /// (CR 601.2f). A card with no mana cost can't be cast this way (CR 118.6).</summary>
    ItsManaCost,

    /// <summary>"You may play it without paying its mana cost": an alternative
    /// cost (CR 118.9), which may be paid for a card with no mana cost too
    /// (CR 118.6a).</summary>
    WithoutPayingItsManaCost,
}
