using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class EffectDefLookAndDistributeReads : SecondEffectRead<EffectDef.LookAndDistribute>
{
    internal override ReadFlow Read(EffectDef.LookAndDistribute node, ref ReadContext read)
    {
        read.Add("operand/private library look", "library order", ReadTime.Resolve);
        return ReadFlow.Children;
    }
}
