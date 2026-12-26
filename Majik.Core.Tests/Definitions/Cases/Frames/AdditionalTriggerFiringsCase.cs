using Majik.Core.Definitions;
using Majik.Core.Effects;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class AdditionalTriggerFiringsCase : FrameCase<RuleEffects.CastOrCopyTriggerCount>
{
    protected override RuleEffects.CastOrCopyTriggerCount Make() => RuleEffects.StaticCastOrCopyTriggerCount();

    protected override Shown<BuiltAbility> Built(RuleEffects.CastOrCopyTriggerCount frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<FrameBuildContext.StaticAbility>());

    protected override Shown<CopySighting> OnACopy(RuleEffects.CastOrCopyTriggerCount frame) =>
        Shown<CopySighting>.Of(new CopySighting(CopyReadings.LiveRuleEffects, frame.Definition));
}
