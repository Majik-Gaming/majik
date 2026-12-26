using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

internal sealed class AttackingSubtypeDoubleStrikePartition : TriggeredLinePartition
{
    internal const string Name = "attacking-subtype-double-strike";
    internal override string Id => Name;

    internal override bool Owns(TriggeredAbilityDef frame) =>
        frame.When is TriggerDef.ObjectAttacks { Host: null } && frame.Effect is EffectDef.GrantKeywords;

    internal override bool Accepts(TriggeredAbilityDef frame) => Matches(frame);

    internal static bool Matches(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.ObjectAttacks
        {
            What: ObjectFilter.HasCardSubtype { Subtype: CardSubtype.Dragon }, Whose: TriggerPlayer.You, Goaded: false, Host: null,
        },
        Effect: EffectDef.GrantKeywords { Who: Affected.TriggeringPermanent, Keywords: [{ Name: "Double strike", Value: null }] } grant,
        Targets.Count: 0, Word: null, Optional: false, If: null,
        FunctionsIn: ZoneType.Battlefield, RequiredAnchor: null,
    } && grant.Duration == DurationDef.UntilEndOfTurn;
}
