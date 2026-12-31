using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class StaticDamageRedirectionDefReads : SecondEffectRead<StaticDamageRedirectionDef>
{
    internal override ReadFlow Read(StaticDamageRedirectionDef node, ref ReadContext read)
    {
        read.Add("source/damage redirection", "Abilities", ReadTime.Event);
        read.Role = "operand/damage";
        read.Time = ReadTime.Event;
        return ReadFlow.Children;
    }
}
