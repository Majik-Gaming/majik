using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class YourGraveyardCardsReads : SecondEffectRead<Affected.YourGraveyardCards>
{
    internal override ReadFlow Read(Affected.YourGraveyardCards node, ref ReadContext read)
    {
        if (node.ExceptSacrificed)
            read.Add("operand/graveyard group", "zone identity", ReadTime.Resolve);
        return ReadFlow.Children;
    }
}
