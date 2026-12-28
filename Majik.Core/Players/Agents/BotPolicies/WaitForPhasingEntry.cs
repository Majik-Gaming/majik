namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class WaitForPhasingEntry() : CastHold(10)
{
    internal override bool Holds(ref CastHoldQuestion cast)
        => CastJudge.WaitsForPhasingEntry(cast.Game, cast.Card);
}
