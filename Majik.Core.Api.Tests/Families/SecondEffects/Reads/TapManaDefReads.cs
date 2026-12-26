using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class TapManaDefReads : SecondEffectRead<TapManaDef>
{
    internal override ReadFlow Read(TapManaDef node, ref ReadContext read)
    {
        if (node.IsPlainTap)
        {
            read.Exclude("CR 106.1, 605.3b (fixed mana output)");
            return ReadFlow.Stop;
        }

        read.Role = "operand/mana condition";
        read.Time = ReadTime.Mana;
        read.ReadChild = ReadActivationCondition;
        return ReadFlow.Children;
    }

    private static bool ReadActivationCondition(string property, object child, ReadContext read)
    {
        if (property != nameof(TapManaDef.ActivationCondition)) return false;
        read.Visit(child, property, read.Role, ReadTime.Offer);
        return true;
    }
}
