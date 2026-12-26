using Majik.Core.Layers;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class UntilEndOfCombatDurationReads : SecondEffectRead<DurationDef>
{
    public UntilEndOfCombatDurationReads() : base(DurationDef.UntilEndOfCombat, "UntilEndOfCombatDuration") { }

    internal override ReadFlow Read(DurationDef node, ref ReadContext read)
    {
        read.Add("operand/duration", "expiry", ReadTime.Expiry);
        return ReadFlow.Stop;
    }
}
