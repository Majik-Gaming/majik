using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>The entry in the declare attackers step that moves one target's attack (CR 508.7).</summary>
internal sealed class ReselectAttackPartition : TriggeredLinePartition
{
    internal const string Name = "entry-reselect-attack";
    internal override string Id => Name;

    internal override bool Owns(TriggeredAbilityDef frame) => frame.Effect is EffectDef.ReselectAttack;
    internal override bool Accepts(TriggeredAbilityDef frame) => Matches(frame);

    internal static bool Matches(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.EntersSelfDuringStep { PrintedReference: not null },
        Effect: EffectDef.ReselectAttack { Who: Affected.Target { Slot: 0, Distributive: false, JoinedSource: null } },
        FunctionsIn: ZoneType.Battlefield, If: null, Optional: false, Word: null, Targets.Count: 1,
    };
}
