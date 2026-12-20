using Majik.Core.Cards;
using Majik.Core.Events;

namespace Majik.Core.Domain.DomainEvents;

/// <summary>Private trigger input for a permanent that was dealt positive damage (CR 120.4, 603.2).
/// Match its exact incarnation at the first hit and publish the firing with the sum at the end.</summary>
internal sealed class DamageReceivedEvent(Permanent recipient, ObjectRef recipientObject) : GameEvent
{
    public Permanent Recipient { get; } = recipient;
    public ObjectRef RecipientObject { get; } = recipientObject;
}
