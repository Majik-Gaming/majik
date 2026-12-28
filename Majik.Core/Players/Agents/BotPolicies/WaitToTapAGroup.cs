namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class WaitToTapAGroup() : CastHold(70)
{
    internal override bool Holds(ref CastHoldQuestion cast)
        => cast.Definition is { } spell && CastJudge.WaitsToTapAGroup(cast.Game, cast.Card, spell);
}
