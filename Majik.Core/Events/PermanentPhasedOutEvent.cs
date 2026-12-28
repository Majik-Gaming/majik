using Majik.Core.Abilities;
using Majik.Core.Cards;

namespace Majik.Core.Events;

/// <summary>CR 603.10b, 702.26b,d. One phasing event with matches taken before any permanent phased out.</summary>
internal sealed class PermanentPhasedOutEvent(IReadOnlyList<Permanent> permanents) : GameEvent
{
    public IReadOnlyList<Permanent> Permanents { get; } = permanents;
    public IReadOnlyList<ObjectRef> Objects { get; } = permanents.Select(card => card.Ref).ToArray();
    internal List<TriggerMatch>? Matches { get; set; }
}
