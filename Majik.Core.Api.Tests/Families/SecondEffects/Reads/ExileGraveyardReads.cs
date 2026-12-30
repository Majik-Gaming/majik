using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class ExileGraveyardReads : SecondEffectRead<EffectDef.ExileFromGraveyards>
{
    internal override ReadFlow Read(EffectDef.ExileFromGraveyards node, ref ReadContext read)
    {
        if (node.Then is null) return ReadFlow.Children;
        read.Add("operand/target graveyard", "zone replacement", ReadTime.Resolve);
        read.Add("operand/target graveyard", "departed player", ReadTime.Resolve);
        return ReadFlow.Children;
    }
}
