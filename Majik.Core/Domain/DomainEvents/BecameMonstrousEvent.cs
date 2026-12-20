using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;

namespace Majik.Core.Domain.DomainEvents;

/// <summary>CR 701.37b, 603.1. A specific battlefield object gained the monstrous designation.</summary>
internal sealed class BecameMonstrousEvent(Permanent permanent, Player controller) : GameEvent
{
    public Permanent Permanent { get; } = permanent;
    public ObjectRef Object { get; } = permanent.Ref;
    public Player Controller { get; } = controller;
}
