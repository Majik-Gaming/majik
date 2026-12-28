namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class HoldUnhelpfulModes() : CastHold(60)
{
    internal override bool Holds(ref CastHoldQuestion cast)
        => cast.Definition is { } spell && !ModeJudge.Worthwhile(cast.Game, cast.Self, cast.Card, spell, alternative: cast.Alternative);
}
