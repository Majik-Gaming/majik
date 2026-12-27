using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class SpellSelectorReads : SecondEffectRead<SpellSelector>
{
    internal override ReadFlow Read(SpellSelector node, ref ReadContext read)
    {
        // The selector keeps its stack filter internal. Follow it at both offer and recheck time (CR 601.2c, 608.2b).
        read.Visit(node.Filter, nameof(SpellSelector.Filter), read.Role, read.Time);
        return ReadFlow.Stop;
    }
}
