using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class WhenYouDoReads : SecondEffectRead<EffectDef.WhenYouDo>
{
    internal override ReadFlow Read(EffectDef.WhenYouDo node, ref ReadContext read)
    {
        if (node.Action is EffectDef.Discard)
            read.Add("operand/discard result", "zone replacement", ReadTime.Resolve);
        return ReadFlow.Children;
    }
}
