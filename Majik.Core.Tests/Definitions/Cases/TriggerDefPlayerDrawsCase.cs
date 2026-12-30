using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class TriggerDefPlayerDrawsCase : RecordCase<TriggerDef.PlayerDraws>
{
    protected override TriggerDef.PlayerDraws Make() => new(TriggerPlayer.AnOpponent, 2);

    internal override IEnumerable<object> Different() =>
    [
        new TriggerDef.PlayerDraws(TriggerPlayer.You, 2),
        new TriggerDef.PlayerDraws(TriggerPlayer.AnOpponent),
        new TriggerDef.PlayerDraws(TriggerPlayer.AnOpponent, 3),
        new TriggerDef.PlayerDraws(TriggerPlayer.AnOpponent, exceptFirstInDrawStep: true),
    ];

    internal override IEnumerable<RefusedDefinition> Refused() =>
    [
        // CR 121.1: a first draw is any draw, and no card prints a sixth.
        Refuse(() => new TriggerDef.PlayerDraws(TriggerPlayer.You, 1)),
        Refuse(() => new TriggerDef.PlayerDraws(TriggerPlayer.You, 6)),
        Refuse(() => new TriggerDef.PlayerDraws((TriggerPlayer)99)),
        // The excepted draw has no number.
        Refuse(() => new TriggerDef.PlayerDraws(TriggerPlayer.You, 2, exceptFirstInDrawStep: true)),
    ];
}
