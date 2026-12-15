using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The frame cases of the records declared in CaseSectionDefs (#6085, PR B).</summary>
internal static class CaseSectionDefsCases
{
    internal sealed class CaseToSolveDefCase : NoGeneratedCardYetFrameCase<CaseToSolveDef>
    {
        protected override CaseToSolveDef Make() => new CaseToSolveDef("To solve: You control three or more artifacts.",
            new ConditionDef.YouControlAtLeast(3, ObjectFilter.Is(CardType.Artifact)));
    }

    internal sealed class CaseSolvedDefCase : NoGeneratedCardYetFrameCase<CaseSolvedDef>
    {
        protected override CaseSolvedDef Make() => new CaseSolvedDef(Seq.Of<FrameDef>(new UnreadSectionLineDef("Solved: You win.")));
    }
}
