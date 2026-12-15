using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The frame cases of the records declared in MaxSpeedDef (#6085, PR B).</summary>
internal static class MaxSpeedDefCases
{
    internal sealed class MaxSpeedDefCase : NoGeneratedCardYetFrameCase<MaxSpeedDef>
    {
        protected override MaxSpeedDef Make() => new MaxSpeedDef(new GraveyardCastPermissionDef());
    }
}
