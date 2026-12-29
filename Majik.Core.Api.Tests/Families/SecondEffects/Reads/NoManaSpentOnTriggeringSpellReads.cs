using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class NoManaSpentOnTriggeringSpellReads : SecondEffectRead<ConditionDef.NoManaSpentOnTriggeringSpell>
{
    internal override ReadFlow Read(ConditionDef.NoManaSpentOnTriggeringSpell node, ref ReadContext read)
    {
        read.Add("operand/triggering cast payment", "committed mana", ReadTime.Event);
        return ReadFlow.Stop;
    }
}
