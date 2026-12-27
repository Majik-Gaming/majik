using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class CreateCreatureTokensReads : SecondEffectRead<EffectDef.CreateCreatureTokens>
{
    internal override ReadFlow Read(EffectDef.CreateCreatureTokens node, ref ReadContext read)
    {
        if (node.HasteUntilEndOfTurn is not null)
            read.Add("operand/created token", "creation replacement", ReadTime.Resolve);
        return ReadFlow.Children;
    }
}
