using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The frame cases of the records declared in UnreadSectionLineDef (#6085, PR B).</summary>
internal static class UnreadSectionLineDefCases
{
    internal sealed class UnreadSectionLineDefCase : NoGeneratedCardYetFrameCase<UnreadSectionLineDef>
    {
        protected override UnreadSectionLineDef Make() => new UnreadSectionLineDef("You have no maximum hand size.");
    }
}
