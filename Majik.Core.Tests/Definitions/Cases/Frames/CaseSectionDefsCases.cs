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

/// <summary>The frame cases of the records declared in CaseSectionDefs (#6085, PR B).</summary>
internal static class CaseSectionDefsCases
{
    internal sealed class CaseToSolveDefCase : NoCardYetFrameCase<CaseToSolveDef>
    {
        protected override CaseToSolveDef Make() => new CaseToSolveDef("To solve: You control three or more artifacts.",
            new ConditionDef.YouControlAtLeast(3, ObjectFilter.Is(CardType.Artifact)));
    }

    internal sealed class CaseSolvedDefCase : NoCardYetFrameCase<CaseSolvedDef>
    {
        protected override CaseSolvedDef Make() => new CaseSolvedDef(Seq.Of<FrameDef>(new UnreadSectionLineDef("Solved: You win.")));
    }
}
