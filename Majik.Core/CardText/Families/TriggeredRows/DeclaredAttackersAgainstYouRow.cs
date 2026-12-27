using Majik.Core.Definitions;

namespace Majik.Core.CardText.Families;

/// <summary>A live intervening-if check on the cohort named by this attack declaration (CR 603.4).</summary>
internal sealed class DeclaredAttackersAgainstYouRow : TriggerConditionRow
{
    internal override string Id => "declared-attackers-against-you";
    internal override bool Matches(ConditionDef condition) => condition is ConditionDef.DeclaredAttackersAgainstYou { Minimum: > 0 };
    internal override TriggerOffer Needs(ConditionDef condition) => TriggerOffer.Player | TriggerOffer.AttackDeclaration;
}
