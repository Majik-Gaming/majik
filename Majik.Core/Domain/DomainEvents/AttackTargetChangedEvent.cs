using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;

namespace Majik.Core.Domain.DomainEvents;

/// <summary>
/// CR 508.7 — an attacking creature's attack was reselected: it attacks <see cref="DefendingPlayerOrPlaneswalker"/>
/// from now on. It is not a declaration: nothing triggers on it, and the creature still attacked what was declared
/// (CR 508.7a). A client moves the attack it shows.
/// </summary>
public sealed class AttackTargetChangedEvent : GameEvent
{
    public Permanent Attacker { get; }

    /// <summary>The player, planeswalker or battle now attacked.</summary>
    public object DefendingPlayerOrPlaneswalker { get; }

    /// <summary>The defending player of the attack as it is now (CR 508.5).</summary>
    public Player? DefendingPlayer { get; }

    public AttackTargetChangedEvent(Permanent attacker, object defendingPlayerOrPlaneswalker)
        : base()
    {
        Attacker = attacker ?? throw new ArgumentNullException(nameof(attacker));
        DefendingPlayerOrPlaneswalker = defendingPlayerOrPlaneswalker
            ?? throw new ArgumentNullException(nameof(defendingPlayerOrPlaneswalker));
        DefendingPlayer = CreatureAttacksEvent.DefendingPlayerOf(defendingPlayerOrPlaneswalker);
    }
}
