using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class IfCastDuringOwnMainReads : SecondEffectRead<EffectDef.IfCastDuringOwnMain>
{
    internal override ReadFlow Read(EffectDef.IfCastDuringOwnMain node, ref ReadContext read)
    {
        read.Add("cast condition", "caster's own main phase", ReadTime.Resolve);
        return ReadFlow.Children;
    }
}
