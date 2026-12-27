using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class OtherAttackingCreaturesSharingTypeReads : SecondEffectRead<QuantityDef.OtherAttackingCreaturesSharingType>
{
    internal const string Role = "operand/other attacking creatures";

    internal override ReadFlow Read(QuantityDef.OtherAttackingCreaturesSharingType node, ref ReadContext read)
    {
        read.Add(Role, "Subtypes", ReadTime.Resolve);
        return ReadFlow.Stop;
    }
}
