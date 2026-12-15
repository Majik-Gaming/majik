using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The frame cases of the records declared in ClassLevelDef (#6085, PR B).</summary>
internal static class ClassLevelDefCases
{
    internal sealed class ClassLevelDefCase : NoGeneratedCardYetFrameCase<ClassLevelDef>
    {
        protected override ClassLevelDef Make() => new ClassLevelDef(2, new CostDef.Mana("{1}{R}"),
            Seq.Of<FrameDef>(new UnreadSectionLineDef("You have no maximum hand size.")));
    }

    internal sealed class BecomesClassLevelDefCase : NoGeneratedCardYetFrameCase<BecomesClassLevelDef>
    {
        protected override BecomesClassLevelDef Make() => new BecomesClassLevelDef(2, "When this Class becomes level 2, target creature gains flying until end of turn.",
            EffectDef.Grant(new Affected.Target(0), "Flying"), Seq.Of(TargetSpec.Target("target creature")));
    }
}
