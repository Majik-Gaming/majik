using Majik.Core.Cards;
using Majik.Core.Events;

namespace Majik.Core.Domain.DomainEvents;

/// <summary>An evolve ability put one or more +1/+1 counters on its source (CR 702.100b).</summary>
internal sealed class CreatureEvolvedEvent(Permanent creature) : GameEvent
{
    internal Permanent Creature { get; } = creature;
    internal ObjectRef Object { get; } = creature.Ref;
}
