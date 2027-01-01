using Majik.Core.Abilities;
using Majik.Core.Definitions;
using Majik.Core.Keywords;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The frame cases of the records declared in TriggeredAbilityDef (#6085, PR B).</summary>
internal static class TriggeredAbilityDefCases
{
    internal sealed class TriggeredAbilityDefCase : FrameCase<TriggeredAbilityDef>
    {
        protected override TriggeredAbilityDef Make() => new TriggeredAbilityDef(new TriggerDef.YourStep(Majik.Core.StateMachine.StepStateType.Upkeep), new EffectDef.TransformSelf());

        protected override Shown<BuiltAbility> Built(TriggeredAbilityDef frame)
        {
            var trigger = BuiltAbility.Of<TriggeredAbility>(
                ability => CopyReadings.TriggerFrame(ability) ?? (object?)ability.KeywordName, frame);
            var marker = frame.Effect switch
            {
                EffectDef.MayPay { Form: EffectDef.PaymentForm.Echo } => "Echo",
                EffectDef.CumulativeUpkeep => CumulativeUpkeepFactory.Keyword,
                _ => null,
            };
            return marker is not null
                ? Shown<BuiltAbility>.Of(BuiltAbility.Of<KeywordAbility>(ability => ability.Keyword, marker), trigger)
                : Shown<BuiltAbility>.Of(trigger);
        }

        protected override Shown<CopySighting> OnACopy(TriggeredAbilityDef frame) =>
            Shown<CopySighting>.Of(new CopySighting(CopyReadings.OwnTriggeredAbilities, frame));
    }
}
