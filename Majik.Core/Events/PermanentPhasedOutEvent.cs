using Majik.Core.Abilities;
using Majik.Core.Cards;

namespace Majik.Core.Events;

/// <summary>CR 603.10b, 702.26b,d. A status change with matches taken before the permanent phased out.</summary>
internal sealed class PermanentPhasedOutEvent(Permanent permanent) : GameEvent
{
    public Permanent Permanent { get; } = permanent;
    public ObjectRef Object { get; } = permanent.Ref;
    internal List<TriggerMatch>? Matches { get; set; }
}
