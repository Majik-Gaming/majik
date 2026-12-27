using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class AttackedPlayerRewardsReads : SecondEffectRead<EffectDef.AttackedPlayerRewards>
{
    internal override ReadFlow Read(EffectDef.AttackedPlayerRewards node, ref ReadContext read)
    {
        read.Add("operand/attacking opponents", "live direct attacks", ReadTime.Resolve);
        read.Add("operand/attacking opponents", "creator replacement", ReadTime.Resolve);
        return ReadFlow.Children;
    }
}
