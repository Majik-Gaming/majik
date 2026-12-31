using Majik.Core.Cards;
using Majik.Core.Events;

namespace Majik.Core.Domain.DomainEvents;

/// <summary>Private trigger input for one source dealing damage as part of a batch (CR 120.4, 603.2c).</summary>
internal sealed class DamageDealtBySourceEvent(Permanent dealer, ObjectRef dealerObject, bool isCombat) : GameEvent
{
    public Permanent Dealer { get; } = dealer;
    public ObjectRef DealerObject { get; } = dealerObject;
    public bool IsCombat { get; } = isCombat;
}
