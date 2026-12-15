using Majik.Core.CardData;
using Majik.Core.CardData.Parsing;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using static Majik.Core.Definitions.PrintedTransformCreatureFaces;
using static Majik.Core.Tests.Definitions.Cases.RecordParts;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The frame cases of the records declared in ChapterDef (#6085, PR B).</summary>
internal static class ChapterDefCases
{
    internal sealed class ChapterDefCase : NoCardYetFrameCase<ChapterDef>
    {
        protected override ChapterDef Make() => new ChapterDef(Seq.Of(1, 2), "I, II — Target creature gains flying until end of turn.",
            EffectDef.Grant(new Affected.Target(0), "Flying"), Seq.Of(TargetSpec.Target("target creature")));
    }

    internal sealed class ReadAheadDefCase : NoCardYetFrameCase<ReadAheadDef>
    {
        protected override ReadAheadDef Make() => new ReadAheadDef();
    }
}
