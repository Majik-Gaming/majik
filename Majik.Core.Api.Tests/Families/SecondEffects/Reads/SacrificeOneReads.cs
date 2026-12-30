using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class SacrificeOneReads : SecondEffectRead<EffectDef.SacrificeOne>
{
    internal override ReadFlow Read(EffectDef.SacrificeOne node, ref ReadContext read)
    {
        read.Add("operand/sacrifice", "Types", ReadTime.Resolve);
        read.Add("operand/sacrifice", "Controller", ReadTime.Resolve);
        return ReadFlow.Stop;
    }
}
