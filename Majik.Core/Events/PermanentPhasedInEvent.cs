using Majik.Core.Cards;

namespace Majik.Core.Events;

/// <summary>CR 702.26c,d. The same permanent is present again without entering the battlefield.</summary>
internal sealed class PermanentPhasedInEvent(Permanent permanent) : GameEvent
{
    public Permanent Permanent { get; } = permanent;
    public ObjectRef Object { get; } = permanent.Ref;
}
