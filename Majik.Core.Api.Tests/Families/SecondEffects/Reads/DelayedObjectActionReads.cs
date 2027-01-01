using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class DelayedObjectActionReads : SecondEffectRead<EffectDef.DelayedObjectAction>
{
    internal override ReadFlow Read(EffectDef.DelayedObjectAction node, ref ReadContext read)
    {
        read.Add("operand/delayed registration", "zone identity", ReadTime.Resolve);
        read.Add("operand/delayed resolution", "zone identity", ReadTime.Resolve);
        read.Add("operand/delayed resolution", "zone replacement", ReadTime.Resolve);
        if (node.Action == TokenFateAction.Sacrifice)
            read.Add("operand/delayed resolution", "Controller", ReadTime.Resolve);
        return ReadFlow.Children;
    }
}
