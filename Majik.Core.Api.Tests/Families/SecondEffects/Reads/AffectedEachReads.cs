using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class AffectedEachReads : SecondEffectRead<Affected.Each>
{
    internal override ReadFlow Read(Affected.Each node, ref ReadContext read)
    {
        if (node.ManaValue is not null)
        {
            read.Add(read.Role + "/group", "ManaCost", read.Time);
            read.Add(read.Role + "/group", "copy", read.Time);
        }
        return ReadFlow.Children;
    }
}
