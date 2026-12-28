using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class PutOwnedCommanderReads : SecondEffectRead<EffectDef.PutOwnedCommander>
{
    internal const string Choice = "operand/owned commander";

    internal override ReadFlow Read(EffectDef.PutOwnedCommander node, ref ReadContext read)
    {
        read.Add(Choice, "Controller", ReadTime.Resolve);
        read.Add(Choice, "zone identity", ReadTime.Resolve);
        if (node.Destination == ZoneType.Hand) read.Add(Choice, "zone replacement", ReadTime.Resolve);
        return ReadFlow.Stop;
    }
}
