using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

internal sealed class AttackingSubtypeDoubleStrikePartition : TriggeredLinePartition
{
    internal const string Name = "attacking-subtype-double-strike";
    internal override string Id => Name;

    internal override bool Owns(TriggeredAbilityDef frame) =>
        frame.When is TriggerDef.ObjectAttacks && frame.Effect is EffectDef.GrantKeywords;

    internal override bool Accepts(TriggeredAbilityDef frame) => Matches(frame);

    internal static bool Matches(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.ObjectAttacks { What: ObjectFilter.HasCardSubtype { Subtype: CardSubtype.Dragon } },
        Effect: EffectDef.GrantKeywords { Who: Affected.TriggeringPermanent, Keywords: [{ Name: "Double strike" }] } grant,
        Targets.Count: 0, Word: null, Optional: false, If: null,
    } && grant.Duration == DurationDef.UntilEndOfTurn;
}
