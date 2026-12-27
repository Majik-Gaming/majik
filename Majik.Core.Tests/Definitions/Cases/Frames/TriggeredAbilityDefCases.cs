using Majik.Core.Abilities;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The frame cases of the records declared in TriggeredAbilityDef (#6085, PR B).</summary>
internal static class TriggeredAbilityDefCases
{
    internal sealed class TriggeredAbilityDefCase : FrameCase<TriggeredAbilityDef>
    {
        protected override TriggeredAbilityDef Make() => new TriggeredAbilityDef(new TriggerDef.YourStep(Majik.Core.StateMachine.StepStateType.Upkeep), new EffectDef.TransformSelf());

        protected override Shown<BuiltAbility> Built(TriggeredAbilityDef frame) =>
            Shown<BuiltAbility>.Of(BuiltAbility.Of<TriggeredAbility>(
                ability => CopyReadings.TriggerFrame(ability) ?? (object?)ability.KeywordName, frame));

        protected override Shown<CopySighting> OnACopy(TriggeredAbilityDef frame) =>
            Shown<CopySighting>.Of(new CopySighting(CopyReadings.OwnTriggeredAbilities, frame));
    }
}
