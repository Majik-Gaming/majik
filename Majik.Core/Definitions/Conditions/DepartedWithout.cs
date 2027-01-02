using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Events;
using Majik.Core.Targeting;

namespace Majik.Core.Definitions;

public abstract partial record ConditionDef
{
    public enum DepartureFact { Blocking, Sacrificed }

    /// <summary>CR 603.4, 603.10a. A move or combat fact from the moment a permanent leaves.</summary>
    public sealed record DepartedWithout(DepartureFact Fact) : ConditionDef
    {
        internal override bool AsksTheEventObject => true;

        internal override ObjectFilter AsFilter() =>
            throw new NotSupportedException("This fact is observed at the move.");

        internal override Func<TriggeredAbility, bool> BindTriggerCheck() => firing =>
        {
            if (firing.EventForTriggerCheck is CardMovedEvent { LeavesBattlefield: true } move
                && DepartingPermanent.SubjectOf(firing) is { } left && move.DepartingObject == left.Ref)
            {
                var wasSo = Fact switch
                {
                    DepartureFact.Blocking => (left.Card as Permanent).IsBlocking(),
                    DepartureFact.Sacrificed => move.Sacrifice is not null,
                    _ => throw new ArgumentOutOfRangeException(nameof(Fact)),
                };
                firing.ObserveDepartureFact(wasSo);
            }

            return firing.Firing.ObservedDepartureFact == false;
        };
    }
}
