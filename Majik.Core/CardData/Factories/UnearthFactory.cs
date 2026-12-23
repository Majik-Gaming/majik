using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Events;
using Majik.Core.Keywords;
using Majik.Core.Players;

namespace Majik.Core.CardData.Factories;

/// <summary>
/// Named-card factory for Unearth ({B}, sorcery): the card's shape and Cycling {2} (CR 702.29).
/// Its spell line, "Return target creature card with mana value 3 or less from your graveyard to the
/// battlefield.", is read from the printed text by the graveyard-return spell family.
/// </summary>
[CardName("Unearth")]
public static class UnearthFactory
{
    public const string CardName = "Unearth";
    public const string PrintedManaCost = "{B}";
    public const string CyclingCost = "{2}";

    /// <summary>
    /// Construct Unearth. In a game the
    /// cycling resolve body publishes <see cref="CardCycledEvent"/> so
    /// CR 702.29d "Whenever a player cycles a card" triggers fire.
    /// </summary>
    public static Sorcery Create(Player owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var card = new Sorcery(CardName, PrintedManaCost);
        card.SetOwner(owner);
        card.SetController(owner);

        // ----------------------------------------------------------------
        // Cycling {2} — CR 702.29. Routed through the shared
        // CyclingFactory primitive; the primitive appends the
        // DiscardSelfCost hand-zone gate (CR 702.29a) and the
        // CardCycledEvent publish (CR 702.29d) automatically.
        // ----------------------------------------------------------------
        CyclingFactory.Build(card, new ManaCostCost(CyclingCost));

        return card;
    }
}
