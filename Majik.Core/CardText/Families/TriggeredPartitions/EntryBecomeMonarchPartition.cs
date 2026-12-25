using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

internal sealed class EntryBecomeMonarchPartition : TriggeredLinePartition
{
    internal const string Name = "entry-become-monarch";
    internal override string Id => Name;
    internal override bool RequiresCreature => true;

    // A creature's own entry is this partition's; every other frame of the instruction is the product's row.
    internal override bool Owns(TriggeredAbilityDef frame) => frame is
        { When: TriggerDef.EntersSelf { PrintedReference: "this creature" }, Effect: EffectDef.BecomeMonarch };
    internal override bool Accepts(TriggeredAbilityDef frame) => Matches(frame);

    internal static bool Matches(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.EntersSelf { PrintedReference: "this creature" },
        Effect: EffectDef.BecomeMonarch,
        FunctionsIn: ZoneType.Battlefield, If: null, Optional: false, Word: null, Targets.Count: 0,
    };
}
