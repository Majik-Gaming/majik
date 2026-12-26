using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class TriggeredAbilityDefReads : SecondEffectRead<TriggeredAbilityDef>
{
    internal override ReadFlow Read(TriggeredAbilityDef node, ref ReadContext read)
    {
        read.ReadChild = ReadInterveningCondition;
        return ReadFlow.Children;
    }

    private static bool ReadInterveningCondition(string property, object child, ReadContext read)
    {
        if (property != nameof(TriggeredAbilityDef.If)) return false;
        read.Visit(child, property, "operand/intervening", ReadTime.Event);
        read.Visit(child, property, "operand/intervening", ReadTime.Resolve);
        return true;
    }
}
