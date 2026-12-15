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

/// <summary>The frame cases of the records declared in GraveyardCastPermissionDef (#6085, PR B).</summary>
internal static class GraveyardCastPermissionDefCases
{
    internal sealed class GraveyardCastPermissionDefCase : NoCardYetFrameCase<GraveyardCastPermissionDef>
    {
        protected override GraveyardCastPermissionDef Make() => new GraveyardCastPermissionDef();
    }
}
