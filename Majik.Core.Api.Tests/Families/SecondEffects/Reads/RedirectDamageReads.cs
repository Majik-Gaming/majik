using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class RedirectDamageReads : SecondEffectRead<EffectDef.RedirectDamage>
{
    internal override ReadFlow Read(EffectDef.RedirectDamage node, ref ReadContext read)
    {
        read.Role = "operand/damage";
        read.Time = ReadTime.Event;
        return ReadFlow.Children;
    }
}
