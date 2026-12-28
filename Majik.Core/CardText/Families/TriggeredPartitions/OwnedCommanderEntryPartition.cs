using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

internal sealed class OwnedCommanderEntryPartition : TriggeredLinePartition
{
    internal const string Name = "owned-commander-entry";

    internal const string Instruction = "you may put a commander you own from the command zone onto the battlefield"
        + PutOwnedCommanderEffectFamily.HasteAndReturn;

    internal override string Id => Name;
    internal override bool RequiresCreature => true;
    internal override bool Owns(TriggeredAbilityDef frame) => frame.Effect is EffectDef.PutOwnedCommander { Destination: ZoneType.Battlefield, Optional: true, HasteAndReturn: true };
    internal override bool Accepts(TriggeredAbilityDef frame) => Matches(frame);

    internal static bool Matches(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.EntersSelf { PrintedReference: "this creature" },
        Effect: EffectDef.PutOwnedCommander { Destination: ZoneType.Battlefield, Optional: true, HasteAndReturn: true },
        Targets.Count: 0, Word: null, Optional: false, If: null,
        FunctionsIn: ZoneType.Battlefield, RequiredAnchor: null,
    };
}
