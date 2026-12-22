using Majik.Core.Definitions;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.CardText.Families;

/// <summary>"At the beginning of your end step, create a P/T [colour] [type] creature token." (CR 513.1, 111.1): one
/// token of one colour with no keywords or abilities, on any permanent.</summary>
internal sealed class YourEndStepTokenPartition : TriggeredLinePartition
{
    internal const string Name = "your-end-step-token";
    internal override string Id => Name;

    internal override bool Owns(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.YourStep { Step: StepStateType.End },
        Effect: EffectDef.CreateCreatureTokens,
    };

    internal override bool Accepts(TriggeredAbilityDef frame) => Matches(frame);

    internal static bool Matches(TriggeredAbilityDef frame) => frame is
    {
        When: TriggerDef.YourStep { Step: StepStateType.End },
        Effect: EffectDef.CreateCreatureTokens
        {
            Count: QuantityDef.Fixed { Value: 1 }, Colors.Count: 1, ExtraTypes.Count: 0, Keywords: [], Abilities.Count: 0,
        },
        FunctionsIn: ZoneType.Battlefield, If: null, Optional: false, Word: null, Targets.Count: 0,
    };
}
