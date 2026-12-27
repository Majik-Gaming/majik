using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class ShareKeywordsReads : SecondEffectRead<EffectDef.ShareKeywords>
{
    internal override ReadFlow Read(EffectDef.ShareKeywords node, ref ReadContext read)
    {
        read.Add("operand/shared keywords", "Abilities", ReadTime.Resolve);
        return ReadFlow.Children;
    }
}
