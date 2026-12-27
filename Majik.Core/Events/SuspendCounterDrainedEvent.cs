using Majik.Core.Cards;
using Majik.Core.Players;

namespace Majik.Core.Events;

/// <summary>CR 702.62a — the last time counter was removed from a card in exile.</summary>
public sealed class SuspendCounterDrainedEvent : GameEvent
{
    public ICard Card { get; }
    public Player Owner { get; }

    internal ObjectRef ExileObject { get; }

    internal SuspendCounterDrainedEvent(ICard card, Player owner, ObjectRef exileObject)
    {
        Card = card ?? throw new ArgumentNullException(nameof(card));
        Owner = owner ?? throw new ArgumentNullException(nameof(owner));
        ExileObject = exileObject;
    }
}
