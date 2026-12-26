using Majik.Core.Keywords;
using Majik.Core.Layers;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class AbilityDefKeywordReads : SecondEffectRead<AbilityDef.Keyword>
{
    internal override ReadFlow Read(AbilityDef.Keyword node, ref ReadContext read)
    {
        if (node.Name == UndyingFactory.Keyword && read.Reader == "undying")
        {
            read.Add("source/undying", "counter cancellation", ReadTime.PreCheck);
            return ReadFlow.Stop;
        }
        return ReadFlow.Children;
    }
}
