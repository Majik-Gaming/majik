using Majik.Core.Layers;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Reads;

internal sealed class UntilYouLoseControlDurationReads : SecondEffectRead<DurationDef>
{
    public UntilYouLoseControlDurationReads() : base(DurationDef.UntilYouLoseControl, "UntilYouLoseControlDuration") { }

    internal override ReadFlow Read(DurationDef node, ref ReadContext read)
    {
        read.Add("operand/duration", "Controller", ReadTime.Expiry);
        return ReadFlow.Stop;
    }
}
