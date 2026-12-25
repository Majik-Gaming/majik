using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"You're the monarch" (CR 724).</summary>
internal sealed class MonarchConditionRow : TriggerConditionRow
{
    internal override string Id => "monarch";

    internal override bool Matches(ConditionDef condition) => condition is ConditionDef.YouAreTheMonarch;
}
