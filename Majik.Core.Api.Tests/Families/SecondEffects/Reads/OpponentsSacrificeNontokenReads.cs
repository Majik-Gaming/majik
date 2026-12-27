using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class OpponentsSacrificeNontokenReads : SecondEffectRead<EffectDef.OpponentsSacrifice>
{
    internal override ReadFlow Read(EffectDef.OpponentsSacrifice node, ref ReadContext read)
    {
        read.Add("operand/sacrifice", "opponents' nontoken permanents", ReadTime.Resolve);
        return ReadFlow.Children;
    }
}
