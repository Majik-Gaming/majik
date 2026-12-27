using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class ControlledByNamedPlayerReads : SecondEffectRead<QuantityDef.ControlledByNamedPlayer>
{
    internal override ReadFlow Read(QuantityDef.ControlledByNamedPlayer node, ref ReadContext read)
    {
        read.Add("operand/named player's battlefield count", "last battlefield before departure", ReadTime.Resolve);
        read.Add("operand/named player's battlefield count", "trigger copy", ReadTime.Resolve);
        return ReadFlow.Children;
    }
}
