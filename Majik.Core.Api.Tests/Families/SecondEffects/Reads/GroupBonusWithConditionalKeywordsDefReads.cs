using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class GroupBonusWithConditionalKeywordsDefReads : SecondEffectRead<GroupBonusWithConditionalKeywordsDef>
{
    internal override ReadFlow Read(GroupBonusWithConditionalKeywordsDef node, ref ReadContext read)
    {
        read.Role = "operand/static selector";
        read.Time = ReadTime.Layers;
        return ReadFlow.Children;
    }
}
