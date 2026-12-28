using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class ConditionalStepReads : SecondEffectRead<EffectDef.Conditional>
{
    internal override ReadFlow Read(EffectDef.Conditional node, ref ReadContext read)
    {
        if (node.Condition is ConditionDef.PlayerCount
            { Who: ConditionDef.CountSubject.TheOpposingPlayer, Measure: ConditionDef.CountMeasure.Hand })
            read.Add("operand/step player's hand", "draw replacement", ReadTime.Resolve);
        return ReadFlow.Children;
    }
}
