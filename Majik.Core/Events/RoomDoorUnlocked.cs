using Majik.Core.Cards;
using Majik.Core.Players;

namespace Majik.Core.Events;

/// <summary>Rule 709.5h–i. This door was unlocked, possibly fully unlocking the Room.</summary>
public sealed class RoomDoorUnlocked(Permanent room, int ordinal, bool fullyUnlocked) : GameEvent
{
    public Permanent Room { get; } = room;
    public int Ordinal { get; } = ordinal;
    public bool FullyUnlocked { get; } = fullyUnlocked;
}

/// <summary>Rule 510.2. One or more creatures of the same controller simultaneously dealt
/// combat damage to the same player, after redirection and prevention.</summary>
public sealed class CreaturesHitPlayer(Player controller, Player damaged, IReadOnlyList<Permanent> creatures) : GameEvent
{
    public Player Controller { get; } = controller;
    public Player Damaged { get; } = damaged;

    /// <summary>The creatures that dealt the damage, for "one or more creatures [that are so] deal
    /// combat damage to a player".</summary>
    public IReadOnlyList<Permanent> Creatures { get; } = creatures;
}
