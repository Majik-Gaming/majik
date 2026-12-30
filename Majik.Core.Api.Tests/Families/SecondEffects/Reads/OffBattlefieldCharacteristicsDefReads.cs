using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class OffBattlefieldCharacteristicsDefReads : SecondEffectRead<OffBattlefieldCharacteristicsDef>
{
    internal override ReadFlow Read(OffBattlefieldCharacteristicsDef node, ref ReadContext read)
    {
        read.Add("source/off-battlefield characteristics", "zone identity", ReadTime.Layers);
        return ReadFlow.Stop;
    }
}
