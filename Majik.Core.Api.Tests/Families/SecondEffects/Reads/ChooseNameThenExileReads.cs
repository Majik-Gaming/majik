using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class ChooseNameThenExileReads : SecondEffectRead<EffectDef.ChooseNameThenExile>
{
    internal override ReadFlow Read(EffectDef.ChooseNameThenExile node, ref ReadContext read)
    {
        read.Add("operand/target zones", "zone replacement", ReadTime.Resolve);
        return ReadFlow.Children;
    }
}
