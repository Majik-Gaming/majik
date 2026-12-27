using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class ExiledGraveyardCountReads : SecondEffectRead<QuantityDef.ExiledGraveyardCount>
{
    internal override ReadFlow Read(QuantityDef.ExiledGraveyardCount node, ref ReadContext read)
    {
        read.Add("operand/committed graveyard exile", "Types", ReadTime.Resolve);
        return ReadFlow.Stop;
    }
}
