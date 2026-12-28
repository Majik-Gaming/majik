using System.Collections.Frozen;
using Majik.Core.Cards;
using Majik.Core.Events;

namespace Majik.Core.Abilities;

/// <summary>
/// CR 603.7c — what a delayed triggered ability was created for: the objects
/// its text calls "it", "that creature", "those cards". Each is that object and
/// no later object of the same card (CR 400.7, <see cref="TrackedObject"/>):
/// "sacrifice it at the beginning of the next end step" does nothing to a
/// creature that left and came back, and "return it" returns nothing once the
/// exiled card has gone elsewhere.
/// <para>Every delayed triggered ability says which it is; none is a default.</para>
/// </summary>
public sealed class About
{
    private readonly IReadOnlyList<TrackedObject> _objects;
    private readonly bool _actsOnThem;
    private readonly FrozenSet<ObjectRef>? _watchedRefs;

    private About(IEnumerable<ICard?> cards, bool actsOnThem)
        : this(cards.Select(TrackedObject.Of).OfType<TrackedObject>().ToList(), actsOnThem)
    {
    }

    private About(IReadOnlyList<TrackedObject> objects, bool actsOnThem)
    {
        _objects = objects;
        _actsOnThem = actsOnThem;
        if (!actsOnThem && objects.Count > 2) _watchedRefs = objects.Select(item => item.Ref).ToFrozenSet();
    }

    /// <summary>The ability names no object: "at the beginning of your next
    /// upkeep, pay {2}{U}{U}", "draw a card at the beginning of the next turn's
    /// upkeep".</summary>
    public static About NoObject { get; } = new(Array.Empty<TrackedObject>(), actsOnThem: false);

    /// <summary>
    /// The ability does something to <paramref name="cards"/> as the objects
    /// they are now ("sacrifice it", "exile them", "return it to the
    /// battlefield"): take them after the move that put them where the ability
    /// expects them. Once none of them is that object any more the ability
    /// resolves and does nothing (CR 603.7c); while some are, its effect acts on
    /// <see cref="StillThere"/> only.
    /// </summary>
    public static About Objects(params ICard?[] cards) => new(cards, actsOnThem: true);

    /// <inheritdoc cref="Objects(ICard?[])"/>
    public static About Objects(IEnumerable<ICard> cards) => new(cards, actsOnThem: true);

    /// <summary>The ability acts on the object named when the original ability triggered (CR 603.7c).</summary>
    internal static About Objects(TriggeringObject named) => new([TrackedObject.Of(named)], actsOnThem: true);

    /// <summary>The ability acts on the objects from a committed entry batch (CR 603.7c).</summary>
    internal static About Objects(IEnumerable<TriggeringObject> named) =>
        new(named.Select(TrackedObject.Of).ToList(), actsOnThem: true);

    internal About CopyWith(IReadOnlyList<TrackedObject> named) => new(named, _actsOnThem);

    /// <summary>
    /// The ability waits for something to happen to <paramref name="cards"/> as
    /// the objects they are now ("when that creature dies this turn, …") and
    /// then does something that does not need them. Its condition asks
    /// <see cref="IsAbout(CardMovedEvent)"/> or <see cref="Names"/>.
    /// </summary>
    public static About Watching(params ICard?[] cards) => new(cards, actsOnThem: false);

    /// <summary>Watch the exact objects an instruction reported, even if a later move has ended them (CR 400.7).</summary>
    internal static About Watching(IEnumerable<TriggeringObject> named) =>
        new(named.DistinctBy(item => item.Object).Select(TrackedObject.Of).ToList(), actsOnThem: false);

    /// <summary>The objects named, each by its <see cref="ObjectRef"/>.</summary>
    public IReadOnlyList<TrackedObject> Named => _objects;

    /// <summary>The objects still available for the delayed instruction (CR 603.7c, 702.26b).</summary>
    public IEnumerable<Card> StillThere =>
        _objects.Select(static o => o.Current is { } card && card is not Permanent { IsPhasedOut: true } ? card : null).OfType<Card>();

    /// <summary><paramref name="card"/> is one of the objects named, and still is.</summary>
    public bool Names(ICard? card) => _objects.Any(o => o.Is(card));

    /// <summary>CR 603.10a — <paramref name="moved"/> is one of the objects
    /// named leaving the battlefield: the permanent that left, not an earlier
    /// or later object of the same card.</summary>
    public bool IsAbout(CardMovedEvent moved)
    {
        ArgumentNullException.ThrowIfNull(moved);
        var left = moved.ObjectThatLeft;
        if (left is not { } reference) return false;
        if (_watchedRefs is { } refs) return refs.Contains(reference);
        foreach (var item in _objects)
            if (item.Ref == reference) return true;
        return false;
    }

    /// <summary>CR 603.7c — the ability acts on objects and none of them is
    /// still that object: it resolves and does nothing.</summary>
    internal bool HasNothingLeftToActOn => _actsOnThem && _objects.Count > 0 && !StillThere.Any();
}
