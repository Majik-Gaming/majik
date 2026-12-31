using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class StaticDamagePreventionDefReads : SecondEffectRead<StaticDamagePreventionDef>
{
    internal override ReadFlow Read(StaticDamagePreventionDef node, ref ReadContext read)
    {
        read.Add("source/damage prevention", "Abilities", ReadTime.Event);
        read.Role = "operand/damage";
        read.Time = ReadTime.Event;
        return ReadFlow.Children;
    }
}
