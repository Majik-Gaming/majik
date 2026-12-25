using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"You control your commander" (CR 903.3).</summary>
internal sealed class YouControlCommanderConditionRow : TriggerConditionRow
{
    internal override string Id => "your-commander";

    internal override bool Matches(ConditionDef condition) => condition is ConditionDef.YouControlYourCommander;
}
