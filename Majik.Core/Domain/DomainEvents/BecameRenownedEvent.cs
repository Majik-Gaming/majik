using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;

namespace Majik.Core.Domain.DomainEvents;

/// <summary>CR 702.112 — a permanent has gained the renowned designation.</summary>
internal sealed class BecameRenownedEvent(Permanent permanent, Player controller) : GameEvent
{
    public Permanent Permanent { get; } = permanent;
    public Player Controller { get; } = controller;
}
