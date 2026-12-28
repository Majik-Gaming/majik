using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Zones;

namespace Majik.Core.Effects;

/// <summary>
/// Static continuous effect for Torpor Orb (Scars of Mirrodin, {2}, Artifact).
///
/// Oracle text: "Creatures entering the battlefield don't cause abilities to trigger."
///
/// CR 614 (replacement/continuous effects) + CR 603 (triggered abilities):
/// While Torpor Orb is present on the battlefield, the <see cref="TriggerManager.CreatureEtbTriggerSuppressionCount"/>
/// is incremented. That counter gates the trigger-evaluation loop in
/// <see cref="TriggerManager.EvaluateTriggers"/> so that no triggered ability
/// whose trigger event is a creature entering the battlefield is queued.
///
/// Multiple simultaneous Torpor Orbs are handled correctly by incrementing
/// once per present Orb. The count is zero when none are present.
///
/// Lifecycle:
///   - Call <see cref="Attach"/> once after creating the effect to subscribe
///     to battlefield moves and register the initial state.
///   - Call <see cref="Detach"/> when the source Orb is permanently removed
///     from the game (e.g. game teardown) to unsubscribe.
///
/// The design intentionally avoids a full <see cref="IStaticAbility"/> /
/// <see cref="StaticAbilityManager"/> registration because the suppression
/// must follow the Orb's battlefield presence — an event-driven
/// model is cleaner than polling <c>ApplyStaticAbilities()</c>.
/// </summary>
public sealed class TorporOrbStaticEffect
{
    private readonly ICard _orb;
    private readonly TriggerManager _triggerManager;
    private readonly IEventBus? _eventBus;
    private readonly Action<CardMovedEvent> _handler;
    private bool _attached;
    private bool _registered;

    public TorporOrbStaticEffect(ICard orb, TriggerManager triggerManager, IEventBus? eventBus = null)
    {
        _orb = orb ?? throw new ArgumentNullException(nameof(orb));
        _triggerManager = triggerManager ?? throw new ArgumentNullException(nameof(triggerManager));
        _eventBus = eventBus;
        _handler = OnEvent;
    }

    /// <summary>
    /// Register the Orb across its battlefield lifetime. The trigger manager pauses it during phasing.
    /// </summary>
    public void Attach()
    {
        if (_attached) return;
        _attached = true;
        _eventBus?.Subscribe(_handler);
        SyncSuppression();
    }

    /// <summary>
    /// Unsubscribe from events and withdraw suppression if currently active.
    /// </summary>
    public void Detach()
    {
        if (!_attached) return;
        _attached = false;
        _eventBus?.Unsubscribe(_handler);
        if (!_registered) return;
        _triggerManager.UnregisterCreatureEntrySuppressor(_orb);
        _registered = false;
    }

    /// <summary>Whether the suppression is currently applied.</summary>
    public bool IsActive => _registered && _orb.IsPresentOnBattlefield;

    private void OnEvent(CardMovedEvent e)
    {
        if (ReferenceEquals(e.Card, _orb)) SyncSuppression();
    }

    private void SyncSuppression()
    {
        // CR 702.26d. Registration follows physical membership, including while the count is paused.
        var onBattlefield = _orb.Zone == ZoneType.Battlefield;
        if (onBattlefield == _registered) return;
        if (onBattlefield) _triggerManager.RegisterCreatureEntrySuppressor(_orb);
        else _triggerManager.UnregisterCreatureEntrySuppressor(_orb);
        _registered = onBattlefield;
    }
}
