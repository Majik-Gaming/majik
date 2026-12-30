using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefLifeGainCase : RecordCase<TriggerDef.LifeGain>
{
    protected override TriggerDef.LifeGain Make() => new(TriggerPlayer.AnOpponent);
}
