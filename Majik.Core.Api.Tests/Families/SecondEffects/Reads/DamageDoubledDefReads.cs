using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class DamageDoubledDefReads : SecondEffectRead<DamageDoubledDef>
{
    internal override ReadFlow Read(DamageDoubledDef node, ref ReadContext read)
    {
        read.Add("source/damage replacement", "Abilities", ReadTime.Event);
        if (node.Recipients is DoubledDamageRecipient.Opponent or DoubledDamageRecipient.OpponentOrTheirPermanent
            or DoubledDamageRecipient.You) read.Add("operand/damage recipient", "Controller", ReadTime.Event);
        read.Role = "operand/damage source";
        read.Time = ReadTime.Event;
        return ReadFlow.Children;
    }
}
