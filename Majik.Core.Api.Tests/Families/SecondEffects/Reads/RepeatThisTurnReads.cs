using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class RepeatThisTurnReads : SecondEffectRead<EffectDef.RepeatThisTurn>
{
    internal override ReadFlow Read(EffectDef.RepeatThisTurn node, ref ReadContext read)
    {
        read.Add("source/delayed registration", "last known information", ReadTime.Event);
        return ReadFlow.Children;
    }
}
