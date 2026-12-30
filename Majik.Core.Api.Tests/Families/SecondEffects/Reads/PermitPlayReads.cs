using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class PermitPlayReads : SecondEffectRead<EffectDef.PermitPlay>
{
    internal override ReadFlow Read(EffectDef.PermitPlay node, ref ReadContext read)
    {
        read.Add("operand/play permission", "zone identity", ReadTime.Expiry);
        return ReadFlow.Children;
    }
}
