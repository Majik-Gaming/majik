using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class TargetSpellManaValueReads : SecondEffectRead<QuantityDef.TargetSpellManaValue>
{
    internal override ReadFlow Read(QuantityDef.TargetSpellManaValue node, ref ReadContext read)
    {
        read.Add("payment price", "ManaCost", ReadTime.Resolve);
        return ReadFlow.Stop;
    }
}
