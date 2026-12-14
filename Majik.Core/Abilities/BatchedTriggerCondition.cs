using Majik.Core.Events;

namespace Majik.Core.Abilities;

/// <summary>
/// Marks a trigger condition as a "whenever one or more ..." trigger
/// (CR 603.2c): one event in which several objects do the thing triggers the
/// ability once, not once per object.
/// </summary>
public interface IBatchedTriggerCondition : ITriggerCondition
{
    /// <summary>For an event of several players' actions: "one or more players ..." fires once for all of
    /// them; "you" and "a player" (false) once for each player in it.</summary>
    bool AcrossPlayers => false;
}

/// <summary>
/// "Whenever one or more [objects] [leave / enter / are put into a zone]"
/// (CR 603.2c). Wraps the per-object condition; the engine publishes one
/// occurrence per moved object. Occurrences carrying the same simultaneous-move
/// marker give the ability one firing, even if other events intervene during publication.
/// </summary>
public sealed class BatchedTriggerCondition : IBatchedTriggerCondition
{
    private readonly ITriggerCondition _perObject;

    public BatchedTriggerCondition(ITriggerCondition perObject)
    {
        _perObject = perObject ?? throw new ArgumentNullException(nameof(perObject));
    }

    public bool AcrossPlayers { get; init; }

    // Read the whole event once, after PublishMatch has deduplicated the matching occurrences.
    internal Action<GameEvent, TriggeredAbility>? CaptureFiring { get; private init; }

    public Type EventType => _perObject.EventType;
    ZoneTriggerTiming ITriggerCondition.ZoneTiming => _perObject.ZoneTiming;
    ZoneTriggerTiming ITriggerCondition.TimingFor(GameEvent e) => _perObject.TimingFor(e);

    public bool Matches(GameEvent e, ITriggeredAbility ability) => _perObject.Matches(e, ability);

    /// <summary>"Whenever one or more" over a per-object event predicate.</summary>
    public static BatchedTriggerCondition On<TEvent>(Func<TEvent, ITriggeredAbility, bool> predicate)
        where TEvent : GameEvent =>
        new(new EventTriggerCondition<TEvent>(predicate));

    internal static BatchedTriggerCondition On<TEvent>(
        Func<TEvent, ITriggeredAbility, bool> predicate,
        Action<TEvent, TriggeredAbility> captureFiring) where TEvent : GameEvent =>
        new(new EventTriggerCondition<TEvent>(predicate))
        {
            CaptureFiring = (e, firing) => captureFiring((TEvent)e, firing),
        };
}
