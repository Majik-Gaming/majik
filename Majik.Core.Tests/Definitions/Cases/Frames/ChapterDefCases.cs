using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The frame cases of the records declared in ChapterDef (#6085, PR B).</summary>
internal static class ChapterDefCases
{
    internal sealed class ChapterDefCase : NoGeneratedCardYetFrameCase<ChapterDef>
    {
        protected override ChapterDef Make() => new ChapterDef(Seq.Of(1, 2), "I, II — Target creature gains flying until end of turn.",
            EffectDef.Grant(new Affected.Target(0), "Flying"), Seq.Of(TargetSpec.Target("target creature")));
    }

    internal sealed class ReadAheadDefCase : NoGeneratedCardYetFrameCase<ReadAheadDef>
    {
        protected override ReadAheadDef Make() => new ReadAheadDef();
    }
}
