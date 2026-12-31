using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"You attacked this turn" or "You attacked with N or more creatures this turn" (CR 508.1).</summary>
internal sealed class AttackedWithConditionRow : TriggerConditionRow
{
    internal override string Id => "attacked-with";

    internal override bool Matches(ConditionDef condition) => condition is ConditionDef.YouAttackedWithAtLeast
        or ConditionDef.CountAtLeast { Minimum: 1, Negated: false, Count: QuantityDef.TurnCount { Fact: QuantityDef.TurnFact.YourAttackers } };
}
