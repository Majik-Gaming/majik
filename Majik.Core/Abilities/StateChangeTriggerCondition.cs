using Majik.Core.Events;

namespace Majik.Core.Abilities;

/// <summary>
/// CR 603.8: the ability triggers as soon as the predicate holds, and can trigger again
/// once its previous firing has left the stack.
/// </summary>
public sealed class StateChangeTriggerCondition : ITriggerCondition
{
    private readonly Func<bool> _predicate;

    /// <summary>
    /// Sentinel — state-change triggers do not participate in event dispatch.
    /// </summary>
    public Type EventType => typeof(StateChangeTriggerCondition);

    public StateChangeTriggerCondition(Func<bool> predicate)
    {
        _predicate = predicate ?? throw new ArgumentNullException(nameof(predicate));
    }

    public bool Matches(GameEvent e, ITriggeredAbility ability) => false;

    internal bool Holds() => _predicate();
}
