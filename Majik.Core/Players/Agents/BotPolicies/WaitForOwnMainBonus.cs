namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class WaitForOwnMainBonus() : CastHold(30)
{
    internal override bool Holds(ref CastHoldQuestion cast)
        => cast.Definition is { } spell && CastJudge.WaitsForOwnMainBonus(cast.Game, cast.Card, spell);
}
