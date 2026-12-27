using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class AdditionalCombatAfterSecondMainReads : SecondEffectRead<EffectDef.AdditionalCombatAfterSecondMain>
{
    internal override ReadFlow Read(EffectDef.AdditionalCombatAfterSecondMain node, ref ReadContext read)
    {
        read.Add("operand/inserted combat", "phase identity", ReadTime.Event);
        return ReadFlow.Children;
    }
}
