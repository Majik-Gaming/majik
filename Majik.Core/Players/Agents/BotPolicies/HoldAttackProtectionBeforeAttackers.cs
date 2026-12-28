namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Attack protection may have to be cast before attackers are declared.</summary>
internal sealed class HoldAttackProtectionBeforeAttackers() : CastHold(0, beforeAttackers: 20)
{
    internal override bool Holds(ref CastHoldQuestion cast) => !AttackProtectionPolicy.HasWorthwhileMode(cast.Game, cast.Card);
}
