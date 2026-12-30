using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Rules;
using Majik.Core.Zones;

namespace Majik.Core.Effects;

/// <summary>
/// Legacy zone-move adapter for a supplied name selector. Registers the chosen name after the
/// permanent enters and removes it when that object leaves (CR 400.7, 602.5a, 614.12).
/// The selector runs outside the standing source scope so rules it installs have their own duration.
/// </summary>
public sealed class ChosenNameRestrictionLifecycle
{
    private readonly Permanent? _source;
    private readonly IEventBus? _eventBus;
    private readonly Func<Player, string> _nameSelector;
    private readonly Player _controller;
    private readonly object _token = new();
    private readonly Action<CardMovedEvent> _handler;
    private bool _attached;
    private bool _registered;
    private string? _chosenName;

    /// <summary>
    /// Build a lifecycle for a permanent that restricts activations by name.
    /// </summary>
    /// <param name="source">The permanent gating the effect. May be null
    /// for test scaffolding — pair with <paramref name="eventBus"/>
    /// = null and Attach() will sync once.</param>
    /// <param name="controller">The player choosing the name as the
    /// permanent enters (CR 614.12a). Passed into the
    /// selector closure.</param>
    /// <param name="nameSelector">Resolves the chosen card name at the
    /// moment the Needle enters the battlefield. Called at most once
    /// per registration; the resolved name is cached until the source
    /// leaves the battlefield.</param>
    /// <param name="eventBus">Event bus for <see cref="CardMovedEvent"/>.
    /// May be null — Attach will still sync once.</param>
    public ChosenNameRestrictionLifecycle(
        Permanent? source,
        Player controller,
        Func<Player, string> nameSelector,
        IEventBus? eventBus)
    {
        _source = source;
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _nameSelector = nameSelector ?? throw new ArgumentNullException(nameof(nameSelector));
        _eventBus = eventBus;
        _handler = OnEvent;
    }

    /// <summary>Whether the suppression is currently registered.</summary>
    public bool IsActive => _registered;

    /// <summary>The chosen card name, or null if not yet registered.</summary>
    public string? ChosenName => _chosenName;

    /// <summary>
    /// Subscribe to zone-move events and register if the source is already
    /// on the battlefield. Idempotent.
    /// </summary>
    public void Attach()
    {
        if (_attached) return;
        _attached = true;
        _eventBus?.Subscribe(_handler);
        Sync();
    }

    /// <summary>
    /// Unsubscribe and remove the registration. Idempotent.
    /// </summary>
    public void Detach()
    {
        if (!_attached) return;
        _attached = false;
        _eventBus?.Unsubscribe(_handler);
        Unregister();
    }

    private bool ActiveGate()
    {
        if (_source == null) return true;
        return _source.Zone == ZoneType.Battlefield;
    }

    private void OnEvent(CardMovedEvent e)
    {
        var moved = e;
        if (_source != null && !ReferenceEquals(moved.Card, _source)) return;
        Sync();
    }

    private void Sync()
    {
        // CR 604.1 — attached to a source already in play or written by a later event, it is this permanent's ability.
        using var standing = StandingSource.Of(_source);
        if (ActiveGate())
        {
            if (_registered) return;
            // Resolve the chosen name lazily — the agent might not be
            // ready to prompt at construction time, but is by the time
            // the Needle resolves and ETBs.
            string name;
            // What the choice sets off is not this permanent's ability.
            using (StandingSource.Of(null)) name = _nameSelector(_controller);
            if (string.IsNullOrEmpty(name))
            {
                // Selector declined to choose — nothing to register.
                // Match Magic semantics: the choice is required, so an
                // empty result here is a fixture-only path; we just no-op
                // rather than throwing.
                return;
            }
            _chosenName = name;
            ActivatedAbilityRestrictions.AddNameRestriction(_token, name);
            _registered = true;
        }
        else
        {
            Unregister();
        }
    }

    private void Unregister()
    {
        if (!_registered) return;
        ActivatedAbilityRestrictions.RemoveNameRestriction(_token);
        _registered = false;
        _chosenName = null;
    }
}
