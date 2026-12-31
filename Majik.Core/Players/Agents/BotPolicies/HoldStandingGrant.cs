namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class HoldStandingGrant() : CastHold(51, 51)
{
    internal override bool Holds(ref CastHoldQuestion cast) => StandingGrantPolicy.Holds(cast.Game, cast.Card);
}
