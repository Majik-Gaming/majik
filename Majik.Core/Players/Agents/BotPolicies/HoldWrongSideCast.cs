namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class HoldWrongSideCast() : CastHold(50)
{
    internal override bool Holds(ref CastHoldQuestion cast)
        => cast.Definition is { } spell && CastJudge.OnlyReachesTheWrongSide(spell, cast.Card, cast.Game);
}
