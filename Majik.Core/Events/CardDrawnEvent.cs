using Majik.Core.Cards;

namespace Majik.Core.Events;

/// <summary>
/// Event fired when a card is drawn.
/// </summary>
public class CardDrawnEvent : GameEvent
{
    /// <summary>
    /// The card that was drawn.
    /// </summary>
    public ICard Card { get; }

    /// <summary>
    /// The player who drew the card.
    /// </summary>
    public Players.Player Player { get; }

    /// <summary>
    /// Which card of the player's turn this draw is (1 for the first), counted
    /// as the card is drawn (CR 603.2): a trigger matched later reads it here,
    /// not the player's count of then.
    /// </summary>
    public int Ordinal { get; }

    /// <summary>The first card the player drew in this draw step of theirs (CR 504.1), however it was drawn.</summary>
    public bool FirstOfDrawStep { get; init; }

    public CardDrawnEvent(ICard card, Players.Player player, int ordinal)
        : base()
    {
        Card = card;
        Player = player;
        Ordinal = ordinal;
    }
}
