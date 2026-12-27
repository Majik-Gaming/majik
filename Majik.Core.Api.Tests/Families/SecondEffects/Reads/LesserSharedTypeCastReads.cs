using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class LesserSharedTypeCastReads : SecondEffectRead<EffectDef.CastLesserSharedTypeFromHand>
{
    internal override ReadFlow Read(EffectDef.CastLesserSharedTypeFromHand node, ref ReadContext read)
    {
        read.Add("operand/private hand cast", "announced mana value", ReadTime.Event);
        read.Add("operand/private hand cast", "announced card types", ReadTime.Event);
        read.Add("operand/private hand cast", "zone identity", ReadTime.Resolve);
        return ReadFlow.Children;
    }
}
