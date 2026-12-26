using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class GraveyardCastPermissionDefReads : SecondEffectRead<GraveyardCastPermissionDef>
{
    internal override ReadFlow Read(GraveyardCastPermissionDef node, ref ReadContext read)
    {
        read.Add("source/cast permission", "alternative price", ReadTime.Offer);
        read.Add("source/cast permission", "zone identity", ReadTime.Offer);
        return ReadFlow.Stop;
    }
}
