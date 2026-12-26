using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ManaOutputSetCouldProduceReads : SecondEffectRead<ManaOutputSet.CouldProduce>
{
    internal override ReadFlow Read(ManaOutputSet.CouldProduce node, ref ReadContext read)
    {
        read.Add("operand/mana output", "copy", ReadTime.Mana);
        read.Add("operand/mana output", "Types", ReadTime.Mana);
        read.Add("operand/mana output", "Controller", ReadTime.Mana);
        if (node.Lands == ReflectedLands.GateYouControl) read.Add("operand/mana output", "Subtypes", ReadTime.Mana);
        if (node.Lands == ReflectedLands.BasicYouControl) read.Add("operand/mana output", "Supertypes", ReadTime.Mana);
        return ReadFlow.Stop;
    }
}
