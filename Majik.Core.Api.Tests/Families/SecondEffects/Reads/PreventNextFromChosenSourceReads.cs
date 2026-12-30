using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class PreventNextFromChosenSourceReads : SecondEffectRead<EffectDef.PreventNextFromChosenSource>
{
    internal override ReadFlow Read(EffectDef.PreventNextFromChosenSource node, ref ReadContext read)
    {
        read.Add("shield/chosen source", "zone identity", ReadTime.Event);
        return ReadFlow.Children;
    }
}
