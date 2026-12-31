using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>CR 400.7, 603.4. Read the original permanent's entry history at firing and resolution.</summary>
internal sealed class SourceEntryHistoryConditionRow : TriggerConditionRow
{
    internal override string Id => "source-entry-history";
    internal override bool Matches(ConditionDef condition) => condition is ConditionDef.SourceEnteredThisTurn
        { Negated: true, Subject: not "it" };
    internal override TriggerOffer Needs(ConditionDef condition) => TriggerOffer.SourcePermanent;
}
