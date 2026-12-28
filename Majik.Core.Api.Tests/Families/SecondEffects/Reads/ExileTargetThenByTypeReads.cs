using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class ExileTargetThenByTypeReads : SecondEffectRead<EffectDef.ExileTargetThenByType>
{
    internal override ReadFlow Read(EffectDef.ExileTargetThenByType node, ref ReadContext read)
    {
        read.Add("operand/graveyard card", "card types before exile", ReadTime.Resolve);
        return ReadFlow.Children;
    }
}
