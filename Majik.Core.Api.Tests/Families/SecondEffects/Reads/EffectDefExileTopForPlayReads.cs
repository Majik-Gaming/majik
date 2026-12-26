using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class EffectDefExileTopForPlayReads : SecondEffectRead<EffectDef.ExileTopForPlay>
{
    internal override ReadFlow Read(EffectDef.ExileTopForPlay node, ref ReadContext read)
    {
        read.Add("operand/unpriced play permission", "alternative price", ReadTime.Offer);
        read.Add("operand/unpriced play permission", "chosen face", ReadTime.Offer);
        read.Add("operand/play permission", "zone identity", ReadTime.Expiry);
        return ReadFlow.Children;
    }
}
