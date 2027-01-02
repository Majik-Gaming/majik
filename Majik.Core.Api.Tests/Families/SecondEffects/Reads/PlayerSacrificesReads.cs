using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class PlayerSacrificesReads : SecondEffectRead<EffectDef.PlayerSacrifices>
{
    internal override ReadFlow Read(EffectDef.PlayerSacrifices node, ref ReadContext read)
    {
        read.Add("operand/sacrifice", "named players' permanents", ReadTime.Resolve);
        return ReadFlow.Children;
    }
}
