using Majik.Core.Layers;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class UntilYourNextTurnDurationReads : SecondEffectRead<DurationDef>
{
    public UntilYourNextTurnDurationReads() : base(DurationDef.UntilYourNextTurn, "UntilYourNextTurnDuration") { }

    internal override ReadFlow Read(DurationDef node, ref ReadContext read)
    {
        read.Add("operand/duration", "expiry", ReadTime.Expiry);
        return ReadFlow.Stop;
    }
}
