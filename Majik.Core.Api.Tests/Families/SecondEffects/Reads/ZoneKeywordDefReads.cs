using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class ZoneKeywordDefReads : SecondEffectRead<ZoneKeywordDef>
{
    internal override ReadFlow Read(ZoneKeywordDef node, ref ReadContext read)
    {
        read.Add("source/zone keyword", "zone identity", ReadTime.Offer);
        return ReadFlow.Stop;
    }
}
