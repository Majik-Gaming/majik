using Majik.Core.Layers;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class UntilEndOfTurnDurationReads : SecondEffectRead<DurationDef>
{
    public UntilEndOfTurnDurationReads() : base(DurationDef.UntilEndOfTurn, "UntilEndOfTurnDuration") { }

    internal override ReadFlow Read(DurationDef node, ref ReadContext read)
    {
        read.Add("operand/duration", "expiry", ReadTime.Expiry);
        return ReadFlow.Stop;
    }
}
