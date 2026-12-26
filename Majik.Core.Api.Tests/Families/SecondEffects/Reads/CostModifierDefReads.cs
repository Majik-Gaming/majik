using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class CostModifierDefReads : SecondEffectRead<CostModifierDef>
{
    internal override ReadFlow Read(CostModifierDef node, ref ReadContext read)
    {
        read.Role = "spell/cost filter";
        read.Time = ReadTime.Pay;
        if (node.Lifetime == ModifierLifetime.Battlefield) read.Add("source/cost modifier", "Controller", read.Time);
        return ReadFlow.Children;
    }
}
