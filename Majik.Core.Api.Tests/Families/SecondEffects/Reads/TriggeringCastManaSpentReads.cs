using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class TriggeringCastManaSpentReads : SecondEffectRead<QuantityDef.TriggeringCastManaSpent>
{
    internal override ReadFlow Read(QuantityDef.TriggeringCastManaSpent node, ref ReadContext read)
    {
        read.Add("operand/triggering cast payment", "committed mana", ReadTime.Event);
        return ReadFlow.Stop;
    }
}
