namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class WaitForAttackProtection() : CastHold(80)
{
    internal override bool Holds(ref CastHoldQuestion cast)
        => cast.Definition is { } spell && CastJudge.WaitsForAttackProtection(cast.Game, cast.Card, spell);
}
