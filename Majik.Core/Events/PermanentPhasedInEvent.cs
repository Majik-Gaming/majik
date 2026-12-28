using Majik.Core.Cards;

namespace Majik.Core.Events;

/// <summary>CR 702.26c,d. The same permanents are present again without entering the battlefield.</summary>
internal sealed class PermanentPhasedInEvent(IReadOnlyList<Permanent> permanents) : GameEvent
{
    public IReadOnlyList<Permanent> Permanents { get; } = permanents;
    public IReadOnlyList<ObjectRef> Objects { get; } = permanents.Select(card => card.Ref).ToArray();
}
