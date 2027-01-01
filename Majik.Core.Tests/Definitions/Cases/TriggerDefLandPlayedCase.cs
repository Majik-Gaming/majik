using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefLandPlayedCase : RecordCase<TriggerDef.LandPlayed>
{
    protected override TriggerDef.LandPlayed Make() =>
        new(TriggerPlayer.AnOpponent) { Nonbasic = true, SaysWhen = true };
}
