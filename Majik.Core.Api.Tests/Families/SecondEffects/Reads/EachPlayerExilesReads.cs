using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class EachPlayerExilesReads : SecondEffectRead<EffectDef.EachPlayerExiles>
{
    internal override ReadFlow Read(EffectDef.EachPlayerExiles node, ref ReadContext read)
    {
        read.Add("operand/choosing player", "departed player", ReadTime.Resolve);
        read.Add("operand/zone card", "zone replacement", ReadTime.Resolve);
        return ReadFlow.Children;
    }
}
