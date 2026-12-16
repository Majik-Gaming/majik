using Majik.Core.Cards;
using Majik.Core.Events;

namespace Majik.Core.Domain.DomainEvents;

/// <summary>CR 509.3d, 509.4 — a new attacker and blocker pair. Both objects
/// are named at the time the pair is formed.</summary>
internal sealed class AttackerBlockedByCreature(Permanent attacker, Permanent blocker, bool putBlocking) : GameEvent
{
    public Permanent Attacker { get; } = attacker;
    public ObjectRef AttackerObject { get; } = attacker.Ref;
    public Permanent Blocker { get; } = blocker;
    public ObjectRef BlockerObject { get; } = blocker.Ref;
    public bool PutBlocking { get; } = putBlocking;
}
