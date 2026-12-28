namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class HoldUnpayableAim() : CastHold(40)
{
    internal override bool Holds(ref CastHoldQuestion cast)
        => cast.Definition is { } spell && !CastJudge.HasPayableAim(cast.Game, cast.Card, spell, cast.Alternative);
}
