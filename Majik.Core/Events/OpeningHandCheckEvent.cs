using Majik.Core.Cards;
using Majik.Core.Players;

namespace Majik.Core.Events;

/// <summary>
/// CR 103.6 — published by <see cref="Majik.Core.Game.GameDriver"/> once per player, after mulligans and before that
/// player takes the actions their opening hand allows (<see cref="Majik.Core.Game.OpeningHandActions"/>), in turn order
/// from the starting player. Carries a snapshot of the hand. It tells a client nothing about the cards.
/// </summary>
public sealed class OpeningHandCheckEvent : GameEvent
{
    /// <summary>The player whose opening hand is being checked.</summary>
    public Player Player { get; }

    /// <summary>Snapshot of the player's post-mulligan hand. The list is
    /// independent of <see cref="Player.Zones"/> so subscribers can move
    /// cards out of hand mid-iteration without invalidating their
    /// enumerator.</summary>
    public IReadOnlyList<ICard> OpeningHand { get; }

    public OpeningHandCheckEvent(Player player, IReadOnlyList<ICard> openingHand)
        : base()
    {
        Player = player ?? throw new ArgumentNullException(nameof(player));
        OpeningHand = openingHand ?? throw new ArgumentNullException(nameof(openingHand));
    }
}
