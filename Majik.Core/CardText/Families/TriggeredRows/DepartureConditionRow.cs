using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>CR 603.4. "A permanent left the battlefield under your control this turn", also printed "a permanent you
/// controlled left the battlefield this turn": whose it was as it left (CR 603.10a), a token too, from the start of the turn.
/// Phasing out is no departure (CR 702.26).</summary>
internal sealed class DepartureConditionRow : TriggerConditionRow
{
    internal override string Id => "permanent-left";

    internal override bool Matches(ConditionDef condition) => condition is ConditionDef.CountAtLeast
    {
        Negated: false, Minimum: 1, Count: QuantityDef.TurnCount { Fact: QuantityDef.TurnFact.Departures },
    };
}
