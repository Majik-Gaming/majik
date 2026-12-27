using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class LookAndCastBySourcePowerReads : SecondEffectRead<EffectDef.LookAndCastBySourcePower>
{
    internal override ReadFlow Read(EffectDef.LookAndCastBySourcePower node, ref ReadContext read)
    {
        read.Add("operand/private resolving cast", "Power", ReadTime.Resolve);
        read.Add("operand/private resolving cast", "additional price", ReadTime.Pay);
        read.Add("operand/private resolving cast", "library order", ReadTime.Resolve);
        return ReadFlow.Stop;
    }
}
