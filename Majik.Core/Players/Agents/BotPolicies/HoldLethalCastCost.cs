namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class HoldLethalCastCost() : CastHold(130)
{
    internal override bool Holds(ref CastHoldQuestion cast)
        => LifeLossRule.Refuses(cast.Game, cast.Self, new PriorityAction.CastSpell(cast.Card, [], AlternativeCost: cast.Alternative));
}
