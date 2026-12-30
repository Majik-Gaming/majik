using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class RepeatWhileReads : SecondEffectRead<EffectDef.RepeatWhile>
{
    internal override ReadFlow Read(EffectDef.RepeatWhile node, ref ReadContext read)
    {
        if (node.Action is EffectDef.Mill)
            read.Add("operand/mill result", "zone replacement", ReadTime.Resolve);
        return ReadFlow.Children;
    }
}
