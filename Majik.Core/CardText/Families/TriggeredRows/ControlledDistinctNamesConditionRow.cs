using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText.Families;

/// <summary>A threshold on distinct names the controller has on the battlefield (CR 201.2, 603.4).</summary>
internal sealed class ControlledDistinctNamesConditionRow : TriggerConditionRow
{
    internal override string Id => "controlled-distinct-names";

    internal override bool Matches(ConditionDef condition) => condition is ConditionDef.CountAtLeast
    {
        Negated: false,
        Count: QuantityDef.InView { Expression: Quantity.DistinctOf { Measure: Quantity.DistinctMeasure.Name } },
    } count && !count.AsksTheSource && count.AsksOnlyPlayers;
}
