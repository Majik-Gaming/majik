using Majik.Core.Cards;
using Majik.Core.Players;

namespace Majik.Core.Events;

/// <summary>CR 701.54d. The Ring has finished tempting this player, including when no creature could be chosen.</summary>
internal sealed class RingTemptedEvent(Player player, Permanent? chosen, int count, ObjectRef? previous) : GameEvent
{
    internal Player Player { get; } = player;
    internal Permanent? Chosen { get; } = chosen;
    internal ObjectRef? ChosenObject { get; } = chosen?.Ref;
    internal int Count { get; } = count;
    internal ObjectRef? Previous { get; } = previous;
}
