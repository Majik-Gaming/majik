using Majik.Core.Definitions;
using Majik.Core.StateMachine;
using Majik.Core.Zones;

namespace Majik.Core.Keywords;

internal static class CumulativeUpkeepFactory
{
    internal const string Keyword = "Cumulative upkeep";

    // CR 702.24a, 603.4. YourStep uses the current controller when it triggers.
    // SourceInZone checks the original object at both firing and resolution.
    internal static TriggeredAbilityDef Frame(EffectDef.CumulativeUpkeep price) =>
        new(new TriggerDef.YourStep(StepStateType.Upkeep), price)
        {
            If = new ConditionDef.SourceInZone(ZoneType.Battlefield),
        };
}
