using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class CreateCreatureTokensReads : SecondEffectRead<EffectDef.CreateCreatureTokens>
{
    internal override ReadFlow Read(EffectDef.CreateCreatureTokens node, ref ReadContext read)
    {
        if (node.ExileAtNextEndStep is not null)
        {
            read.Add("created tokens", "entry replacements", ReadTime.Resolve);
            read.Add("created tokens", "object identity", ReadTime.Resolve);
            read.Add("created tokens", "delayed firing", ReadTime.Resolve);
        }
        if (node is { TappedAndAttacking: true, Count: QuantityDef.OpponentsAttackedThisTurn })
        {
            read.Add("attack history tokens", "departed opponent", ReadTime.Resolve);
            read.Add("attack history tokens", "creation replacement", ReadTime.Resolve);
        }
        if (node.HasteUntilEndOfTurn is not null)
            read.Add("operand/created token", "creation replacement", ReadTime.Resolve);
        return ReadFlow.Children;
    }
}
