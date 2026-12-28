using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>The creature's own declaration while its controller has another creature carrying the named subtype
/// (CR 508.3a, 603.2), whoever controls that attachment (CR 301.5d). The qualification is part of the event, so losing the
/// other attachment in response does not undo the firing. The paired instruction makes the source unable to be blocked this turn (CR 509.1b).</summary>
internal sealed class SelfAttackWithAnotherBearerRow : TriggerEventRow
{
    internal override string Id => "self-attack-with-another-bearer";

    internal override TriggerOffer Offers(TriggerDef trigger) => TriggerOffer.Source | TriggerOffer.SourcePermanent;

    internal override bool Matches(TriggerDef trigger) => trigger is TriggerDef.AttacksSelf
    {
        While: ConditionDef.YouControl { ArticleEach: false, Filter: var other },
    } && CountNoun.PrintAnotherBearer(other) is not null;

    internal override bool AcceptsInstruction(EffectDef effect) => effect is EffectDef.RestrictCombat
    {
        Who: Affected.ThisObject { PrintedReference: "this creature" },
        Restrictions: [CombatRestriction.CannotBeBlocked], Duration: null,
    };
}
