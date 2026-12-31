using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefObjectLeavesCase : RecordCase<TriggerDef.ObjectLeaves>
{
    protected override TriggerDef.ObjectLeaves Make() => new(TriggerPlayer.You, ObjectFilter.Any, DepartureEvent.Dies);

    internal override IEnumerable<object> Different() =>
    [
        new TriggerDef.ObjectLeaves(TriggerPlayer.APlayer, ObjectFilter.Any & !ObjectFilter.Is(CardType.Creature),
            DepartureEvent.ReturnsToHand, OneOrMore: true),
        new TriggerDef.ObjectLeaves(TriggerPlayer.APlayer, ObjectFilter.Is(CardType.Creature), DepartureEvent.PutIntoGraveyard)
        { GraveyardOf = TriggerPlayer.You, WatchFromBattlefield = true },
    ];
}
