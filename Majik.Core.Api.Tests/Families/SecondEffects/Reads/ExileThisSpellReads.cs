using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class ExileThisSpellReads : SecondEffectRead<EffectDef.ExileThisSpell>
{
    internal override ReadFlow Read(EffectDef.ExileThisSpell node, ref ReadContext read)
    {
        read.Add("source/exile on resolution", "copy", ReadTime.Resolve);
        return ReadFlow.Stop;
    }
}
