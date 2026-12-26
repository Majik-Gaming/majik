using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>"You control the artifact with the greatest mana value or tied for the greatest mana value" (CR 202.3).</summary>
internal sealed class GreatestConditionRow : TriggerConditionRow
{
    internal override string Id => "greatest";

    internal override bool Matches(ConditionDef condition) =>
        condition is ConditionDef.YouControlGreatest { Of: CardType.Artifact, By: GreatestMeasure.ManaValue };
}
