using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>A threshold on the controller's own gain or loss of life this turn (CR 119.3–4, 603.4).</summary>
internal sealed class ControllerLifeChangedConditionRow : TriggerConditionRow
{
    internal override string Id => "controller-life-changed";

    internal override bool Matches(ConditionDef condition) => condition is ConditionDef.PreviousTurn { Fact: ConditionDef.PreviousTurnFact.ControllerLostLife } or ConditionDef.CountAtLeast
    {
        Negated: false,
        Count: QuantityDef.LifeGainedThisTurn or QuantityDef.TurnCount { Fact: QuantityDef.TurnFact.YourLifeLost },
    };
}
