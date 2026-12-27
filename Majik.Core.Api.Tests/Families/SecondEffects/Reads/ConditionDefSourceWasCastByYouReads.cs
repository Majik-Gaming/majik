using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class ConditionDefSourceWasCastByYouReads : SecondEffectRead<ConditionDef.SourceWasCastByYou>
{
    internal override ReadFlow Read(ConditionDef.SourceWasCastByYou node, ref ReadContext read)
    {
        read.Add("source/cast condition", "caster seat", ReadTime.Event);
        read.Add("source/cast condition", "caster seat", ReadTime.Resolve);
        return ReadFlow.Stop;
    }
}
