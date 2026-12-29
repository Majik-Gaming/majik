using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class ConditionDefGraveyardCountCase : RecordCase<ConditionDef.GraveyardCount>
{
    protected override ConditionDef.GraveyardCount Make() => new(
        Quantity.Count(Selector.CardsIn(ZoneType.Graveyard, ObjectFilter.OwnedByYou & ObjectFilter.PermanentCard)),
        ConditionDef.CountComparison.AtLeast, 4);

    internal override IEnumerable<object> Different() =>
        [new ConditionDef.GraveyardCount(Quantity.CardTypesAmong(Selector.CardsIn(ZoneType.Graveyard)),
            ConditionDef.CountComparison.AtLeast, 4)];
}
