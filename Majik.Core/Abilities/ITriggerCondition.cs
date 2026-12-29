using Majik.Core.Events;

namespace Majik.Core.Abilities;

internal enum ZoneTriggerTiming
{
    Ordinary,
    LookBack,
    Arrival,
    Inapplicable,
}

/// <summary>
/// Predicate that decides whether a game event causes a triggered ability to fire.
/// </summary>
public interface ITriggerCondition
{
    /// <summary>
    /// Concrete event type this condition cares about. Used by TriggerManager to
    /// subscribe selectively and short-circuit non-matching events.
    /// </summary>
    Type EventType { get; }

    /// <summary>True when it fires only as its own permanent enters ("When this creature
    /// enters", CR 603.6a): on the battlefield that has happened.</summary>
    bool FiresOnlyOnOwnEntry => false;

    internal ZoneTriggerTiming ZoneTiming => DefaultTiming(EventType);

    internal static ZoneTriggerTiming DefaultTiming(Type eventType)
    {
        if (typeof(CardMovedEvent).IsAssignableFrom(eventType) || typeof(PermanentSacrificedEvent).IsAssignableFrom(eventType))
            throw new InvalidOperationException("A zone-change condition requires an explicit timing builder (CR 603.10a).");
        return ZoneTriggerTiming.Ordinary;
    }

    internal ZoneTriggerTiming TimingFor(GameEvent e) => ZoneTiming;

    /// <summary>
    /// True iff the event causes the ability to fire.
    /// </summary>
    bool Matches(GameEvent e, ITriggeredAbility ability);
}

/// <summary>A look-back condition with the predicate invariant required by definition records.
/// A firing needs its own executable origin to be carried.</summary>
internal interface ICopiableRulesTrigger : ITriggerCondition;

/// <summary>A delayed trigger that names the object made by a committed move (CR 400.7e).</summary>
internal interface INamesCommittedArrival : ITriggerCondition;

/// <summary>A trigger that records an actual firing. A legality query must leave
/// that record alone, and reversing the action must undo it (CR 734.1).</summary>
internal interface IRecordsTriggerFiring : ITriggerCondition
{
    void Queued(ITriggeredAbility firing);
    void Withdrawn(ITriggeredAbility firing);
}
