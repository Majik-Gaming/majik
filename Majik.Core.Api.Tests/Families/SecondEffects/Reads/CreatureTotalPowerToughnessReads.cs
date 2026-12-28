using Majik.Core.Definitions;

namespace Majik.Core.Api.Tests.Families.SecondEffects;

internal sealed class CreatureTotalPowerToughnessReads : SecondEffectRead<CostSpellFilter.CreatureTotalPowerToughnessAtMost>
{
    internal override ReadFlow Read(CostSpellFilter.CreatureTotalPowerToughnessAtMost node, ref ReadContext read)
    {
        if (read.AddChosenFace()) return ReadFlow.Stop;
        var role = read.Role + "/" + read.RecordName;
        read.Add(role, "Types", read.Time);
        read.Add(role, "Power", read.Time);
        read.Add(role, "Toughness", read.Time);
        return ReadFlow.Stop;
    }
}
