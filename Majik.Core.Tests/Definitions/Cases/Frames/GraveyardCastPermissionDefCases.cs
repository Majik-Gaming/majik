using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

/// <summary>The frame cases of the records declared in GraveyardCastPermissionDef (#6085, PR B).</summary>
internal static class GraveyardCastPermissionDefCases
{
    internal sealed class GraveyardCastPermissionDefCase : NoGeneratedCardYetFrameCase<GraveyardCastPermissionDef>
    {
        protected override GraveyardCastPermissionDef Make() => new GraveyardCastPermissionDef();
    }
}
