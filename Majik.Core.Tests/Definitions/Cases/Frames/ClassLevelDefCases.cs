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

/// <summary>The frame cases of the records declared in ClassLevelDef (#6085, PR B).</summary>
internal static class ClassLevelDefCases
{
    internal sealed class ClassLevelDefCase : NoCardYetFrameCase<ClassLevelDef>
    {
        protected override ClassLevelDef Make() => new ClassLevelDef(2, new CostDef.Mana("{1}{R}"),
            Seq.Of<FrameDef>(new UnreadSectionLineDef("You have no maximum hand size.")));
    }

    internal sealed class BecomesClassLevelDefCase : NoCardYetFrameCase<BecomesClassLevelDef>
    {
        protected override BecomesClassLevelDef Make() => new BecomesClassLevelDef(2, "When this Class becomes level 2, target creature gains flying until end of turn.",
            EffectDef.Grant(new Affected.Target(0), "Flying"), Seq.Of(TargetSpec.Target("target creature")));
    }
}
