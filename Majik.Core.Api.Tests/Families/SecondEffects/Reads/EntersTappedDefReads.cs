using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class EntersTappedDefReads : SecondEffectRead<EntersTappedDef>
{
    internal override ReadFlow Read(EntersTappedDef node, ref ReadContext read)
    {
        read.Add("source/entry replacement", "Abilities", ReadTime.Event);
        return ReadFlow.Stop;
    }
}
