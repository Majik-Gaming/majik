using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class PayLifeOrEntersTappedReads : SecondEffectRead<PayLifeOrEntersTappedDef>
{
    internal override ReadFlow Read(PayLifeOrEntersTappedDef node, ref ReadContext read)
    {
        read.Add("source/entry replacement", "Abilities", ReadTime.Event);
        return ReadFlow.Stop;
    }
}
