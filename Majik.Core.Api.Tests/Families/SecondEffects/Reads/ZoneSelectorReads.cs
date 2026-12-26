using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class ZoneSelectorReads : SecondEffectRead<ZoneSelector>
{
    internal override ReadFlow Read(ZoneSelector node, ref ReadContext read)
    {
        if (node.Zone == ZoneType.Battlefield) return ReadFlow.Children;

        // CR 709.4, 712.8a, 715.4: characteristics off the battlefield can depend on the face.
        if (ReadContext.ReadsCharacteristics(node.Filter))
        {
            read.Add(read.Role + "/card in " + node.Zone, "other faces", read.Time);
            if (node.Zone == ZoneType.Stack) read.Add(read.Role + "/card in " + node.Zone, "copy", read.Time);
            return ReadFlow.Stop;
        }

        read.ExcludeOffBattlefield();
        return ReadFlow.Stop;
    }
}
