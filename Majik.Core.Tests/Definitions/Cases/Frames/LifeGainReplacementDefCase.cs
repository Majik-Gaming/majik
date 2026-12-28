using Majik.Core.Definitions;
using Majik.Core.Effects;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class LifeGainReplacementDefCase : FrameCase<LifeGainReplacementDef>
{
    protected override LifeGainReplacementDef Make() => new(TriggerPlayer.You, LifeGainChange.Multiply, 2);
    protected override Shown<BuiltAbility> Built(LifeGainReplacementDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<FrameBuildContext.StaticAbility>());
    protected override Shown<CopySighting> OnACopy(LifeGainReplacementDef frame) =>
        Shown<CopySighting>.Nothing("the copy gets its own replacement, counted by Replacements");
    protected override int Replacements(LifeGainReplacementDef frame) => 1;
}

internal sealed class CantGainLifeDefCase : FrameCase<CantGainLifeDef>
{
    protected override CantGainLifeDef Make() => new(TriggerPlayer.APlayer);
    protected override Shown<BuiltAbility> Built(CantGainLifeDef frame) =>
        Shown<BuiltAbility>.Of(BuiltAbility.Of<FrameBuildContext.StaticAbility>());
    protected override Shown<CopySighting> OnACopy(CantGainLifeDef frame) =>
        Shown<CopySighting>.Nothing("the copy gets its own prohibition, counted by Replacements");
    protected override int Replacements(CantGainLifeDef frame) => 1;
}
