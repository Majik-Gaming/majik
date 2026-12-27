using Majik.Core.Definitions;
using Majik.Core.Effects;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class AdditionalTriggerFiringsCase : FrameCase<RuleEffects.TriggerCountFrame>
{
    protected override RuleEffects.TriggerCountFrame Make() => RuleEffects.StaticCastOrCopyTriggerCount();

    protected override Shown<BuiltAbility> Built(RuleEffects.TriggerCountFrame frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<FrameBuildContext.StaticAbility>());

    protected override Shown<CopySighting> OnACopy(RuleEffects.TriggerCountFrame frame) =>
        Shown<CopySighting>.Of(new CopySighting(CopyReadings.LiveRuleEffects, frame.Definition));
}
