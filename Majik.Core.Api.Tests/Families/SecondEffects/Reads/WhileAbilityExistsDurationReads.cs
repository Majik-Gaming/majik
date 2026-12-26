using Majik.Core.Layers;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class WhileAbilityExistsDurationReads : SecondEffectRead<DurationDef>
{
    public WhileAbilityExistsDurationReads() : base(DurationDef.WhileAbilityExists, "WhileAbilityExistsDuration") { }

    internal override ReadFlow Read(DurationDef node, ref ReadContext read)
    {
        read.Add("source/duration", "Abilities", ReadTime.Layers);
        return ReadFlow.Stop;
    }
}
