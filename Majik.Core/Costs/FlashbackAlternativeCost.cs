using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Costs;

internal enum FlashbackOrigin
{
    Legacy,
    Printed,
    TemporaryMana,
    TemporaryFree,
    Static,
}

/// <summary>
/// CR 702.34 — Flashback. May be cast from the graveyard by paying the
/// flashback cost INSTEAD of the printed cost. After resolution (or if
/// the spell would otherwise leave the stack), the card is exiled.
/// </summary>
public sealed class FlashbackAlternativeCost : IAlternativeCost
{
    // Offers carry the chosen ability even when multiple flashbacks charge the same amount.
    internal FlashbackOrigin Origin { get; init; }

    public string Description => $"Flashback {AlternativeManaCost}";
    public ManaCost AlternativeManaCost { get; }

    public FlashbackAlternativeCost(ManaCost flashbackCost)
    {
        AlternativeManaCost = flashbackCost ?? throw new ArgumentNullException(nameof(flashbackCost));
    }

    public bool CanCastFor(ICard card, Player caster) =>
        card.Zone == ZoneType.Graveyard
        && ReferenceEquals(card.Owner, caster);

    /// <summary>CR 118.6 — a flashback an effect gave the card "equal to its
    /// mana cost" (<see cref="PermittedCastPrice.ItsManaCost"/>) can't be paid
    /// for a card with none. A printed or free flashback is its own cost
    /// (CR 118.6a): where the card was given a free one too, a cast for
    /// nothing is that one.</summary>
    public bool ChargesItsManaCost(ICard card) =>
        Origin switch
        {
            FlashbackOrigin.Static or FlashbackOrigin.TemporaryMana => true,
            FlashbackOrigin.Legacy =>
                card is Card { RuntimeFlashbackChargesItsManaCost: true, RuntimeFlashbackCost: { } given } granted
                && AlternativeManaCost.Equals(given)
                && !(granted.RuntimeFreeFlashback && AlternativeManaCost.Equals(ManaCost.Zero)),
            _ => false,
        };

    public void OnResolved(ICard card, Player caster)
    {
        // CR 702.34a — as it resolves, exile the card instead of putting it
        // anywhere else. Out of the stack zone list (where the cast put it),
        // not the graveyard's. The other exits (a counter, CR 608.2b) apply
        // the same rule through Spells.SpellStackExit.
        if (card.Zone == ZoneType.Exile) return;
        Majik.Core.Spells.SpellStackExit.MoveWithoutEvents(card, ZoneType.Exile);
    }
}
