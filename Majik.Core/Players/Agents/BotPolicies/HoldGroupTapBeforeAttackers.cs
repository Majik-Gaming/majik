namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>A group tap can change who attacks or blocks before attackers are declared.</summary>
internal sealed class HoldGroupTapBeforeAttackers() : CastHold(0, beforeAttackers: 10)
{
    internal override bool Holds(ref CastHoldQuestion cast) => !GroupTapPolicy.HasWorthwhileMode(cast.Game, cast.Card);
}
