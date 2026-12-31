using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>An opponent lost life this turn, including life paid or lost without damage (CR 119.3–4, 603.4).</summary>
internal sealed class OpponentLostLifeConditionRow : TriggerConditionRow
{
    internal override string Id => "opponent-lost-life";

    internal override bool Matches(ConditionDef condition) => condition is ConditionDef.PreviousTurn { Fact: ConditionDef.PreviousTurnFact.OpponentLostLife } or ConditionDef.CountAtLeast
    {
        Minimum: 1, Count: QuantityDef.TurnCount { Fact: QuantityDef.TurnFact.OpponentLifeLost },
    };
}
