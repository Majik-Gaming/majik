using Majik.Core.Cards;

namespace Majik.Core.Events;

/// <summary>
/// <see cref="Majik.Core.Costs.DiscardSelfCost"/> publishes this event when
/// the player discards the card to pay for cycling (CR 702.29a, 702.29c).
/// Listeners can inspect the card's types and queue triggers above the
/// cycling ability, even if that ability is later countered. A listener
/// that cares about both cycling and discarding triggers only once for
/// the payment (CR 702.29d).
/// </summary>
public class CardCycledEvent : GameEvent
{
    /// <summary>The card that was cycled in the zone it reached after the discard (CR 702.29c).</summary>
    public ICard Card { get; }

    /// <summary>The player who cycled the card.</summary>
    public Players.Player Player { get; }

    public CardCycledEvent(ICard card, Players.Player player)
        : base()
    {
        Card = card ?? throw new ArgumentNullException(nameof(card));
        Player = player ?? throw new ArgumentNullException(nameof(player));
    }
}
