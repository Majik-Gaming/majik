using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class CreaturesThatAttackedThisTurnReads : SecondEffectRead<Affected.CreaturesThatAttackedThisTurn>
{
    internal override ReadFlow Read(Affected.CreaturesThatAttackedThisTurn node, ref ReadContext read)
    {
        read.Add("operand/earlier attackers", "declaration and object identity", ReadTime.Resolve);
        return ReadFlow.Stop;
    }
}
