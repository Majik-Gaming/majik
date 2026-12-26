using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class RevealOrEntersTappedDefReads : SecondEffectRead<RevealOrEntersTappedDef>
{
    internal override ReadFlow Read(RevealOrEntersTappedDef node, ref ReadContext read)
    {
        read.Add("source/entry replacement", "Abilities", ReadTime.Event);
        // CR 709.4, 712.8a, 715.4: the revealed card is read in the hand.
        read.Add("operand/revealed card in Hand", "other faces", ReadTime.Event);
        if (node.OrElse is not null)
            read.Uncovered("operand/reveal exception");
        return ReadFlow.Stop;
    }
}
