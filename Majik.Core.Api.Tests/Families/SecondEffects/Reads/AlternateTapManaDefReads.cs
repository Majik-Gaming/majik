using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class AlternateTapManaDefReads : SecondEffectRead<AlternateTapManaDef>
{
    internal override ReadFlow Read(AlternateTapManaDef node, ref ReadContext read)
    {
        read.Add("operand/mana condition", "copy", ReadTime.Mana);
        read.Add("operand/mana condition", "Subtypes", ReadTime.Mana);
        read.Add("operand/mana condition", "Controller", ReadTime.Mana);
        read.Add("operand/mana condition", "Types", ReadTime.Mana);
        return ReadFlow.Stop;
    }
}
