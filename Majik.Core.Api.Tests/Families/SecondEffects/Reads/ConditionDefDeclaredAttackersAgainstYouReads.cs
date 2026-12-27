using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class ConditionDefDeclaredAttackersAgainstYouReads : SecondEffectRead<ConditionDef.DeclaredAttackersAgainstYou>
{
    internal override ReadFlow Read(ConditionDef.DeclaredAttackersAgainstYou node, ref ReadContext read)
    {
        read.Add("operand/intervening/defenders", "Controller", read.Time);
        read.Add("operand/intervening/attackers", "object identity", read.Time);
        return ReadFlow.Stop;
    }
}
