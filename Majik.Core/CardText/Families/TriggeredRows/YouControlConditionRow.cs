using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"You control a [noun]", "... three or more [noun]s", "... no other [noun]s" and "... another [noun]"
/// (CR 109.5). A noun that asks something of the source itself is in no row.</summary>
internal sealed class YouControlConditionRow : TriggerConditionRow
{
    internal override string Id => "you-control";

    internal override bool LooksBack => true;
    internal override bool Matches(ConditionDef condition) => condition is ConditionDef.YouControl or ConditionDef.YouControlAtLeast
        or ConditionDef.YouControlNone or ConditionDef.YouControlExactlyOne
        && !condition.AsksTheSource;
}
