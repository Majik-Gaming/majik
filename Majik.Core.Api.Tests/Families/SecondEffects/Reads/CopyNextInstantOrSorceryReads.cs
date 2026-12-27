using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class CopyNextInstantOrSorceryReads : SecondEffectRead<EffectDef.CopyNextInstantOrSorcery>
{
    internal override ReadFlow Read(EffectDef.CopyNextInstantOrSorcery node, ref ReadContext read)
    {
        read.Add("operand/next instant or sorcery cast", "last known information", ReadTime.Resolve);
        return ReadFlow.Stop;
    }
}
