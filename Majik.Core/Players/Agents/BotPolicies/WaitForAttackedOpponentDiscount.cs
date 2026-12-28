namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class WaitForAttackedOpponentDiscount() : CastHold(20, 10)
{
    internal override bool Holds(ref CastHoldQuestion cast)
        => CastJudge.WaitsForAttackedOpponentDiscount(cast.Game, cast.Card, cast.Alternative, cast.Additional);
}
