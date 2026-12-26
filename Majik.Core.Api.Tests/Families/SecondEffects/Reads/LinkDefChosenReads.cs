using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class LinkDefChosenReads : SecondEffectRead<LinkDef.Chosen>
{
    internal override ReadFlow Read(LinkDef.Chosen node, ref ReadContext read)
    {
        read.Add(read.Role + "/link", "zone identity", read.Time);
        return ReadFlow.Children;
    }
}
