using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class CounterPlacementDefReads : SecondEffectRead<CounterPlacementDef>
{
    internal override ReadFlow Read(CounterPlacementDef node, ref ReadContext read)
    {
        read.Add("source/counter replacement", "Controller", ReadTime.Event);
        return ReadFlow.Stop;
    }
}
