using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class CostDefManaReads : SecondEffectRead<CostDef.Mana>
{
    internal override ReadFlow Read(CostDef.Mana node, ref ReadContext read)
    {
        read.Exclude("CR 107.3, 118.1 (fixed or announced printed mana component)");
        return ReadFlow.Stop;
    }
}
