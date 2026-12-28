using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class DrawReplacementDefCase : FrameCase<DrawReplacementDef>
{
    protected override DrawReplacementDef Make() =>
        new(TriggerPlayer.You, new EffectDef.Draw(QuantityDef.Of(2)), "Draw two cards instead?");

    protected override Shown<BuiltAbility> Built(DrawReplacementDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<FrameBuildContext.StaticAbility>());

    protected override Shown<CopySighting> OnACopy(DrawReplacementDef frame) =>
        Shown<CopySighting>.Nothing("the copy gets one draw replacement, counted by Replacements");

    protected override int Replacements(DrawReplacementDef frame) => 1;
}
