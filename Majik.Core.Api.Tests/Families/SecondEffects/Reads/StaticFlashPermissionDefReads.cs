using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class StaticFlashPermissionDefReads : SecondEffectRead<StaticFlashPermissionDef>
{
    internal override ReadFlow Read(StaticFlashPermissionDef node, ref ReadContext read)
    {
        read.Role = "spell/flash permission";
        read.Time = ReadTime.Offer;
        read.Add("source/flash permission", "Controller", read.Time);
        read.Add("source/flash permission", "Abilities", read.Time);
        return ReadFlow.Children;
    }
}
