using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class ExileGraveyardReads : SecondEffectRead<EffectDef.ExileGraveyard>
{
    internal override ReadFlow Read(EffectDef.ExileGraveyard node, ref ReadContext read)
    {
        read.Add("operand/target graveyard", "zone replacement", ReadTime.Resolve);
        read.Add("operand/target graveyard", "departed player", ReadTime.Resolve);
        return ReadFlow.Children;
    }
}
