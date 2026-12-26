using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>The condition needs a single entering object (CR 603.2c, 603.4).</summary>
internal sealed class EntrantNamesConditionRow : TriggerConditionRow
{
    internal override string Id => "entrant-names";

    internal override bool Matches(ConditionDef condition) => condition is ConditionDef.EntrantHasNoNamesake;

    internal override TriggerOffer Needs(ConditionDef condition) => TriggerOffer.Object;

    internal override bool AcceptsEvent(TriggerDef trigger) => trigger is TriggerDef.ObjectEnters { OneOrMore: false };
}
