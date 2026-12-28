namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class HoldAnnouncedTokenCast() : CastHold(110)
{
    internal override bool Holds(ref CastHoldQuestion cast)
        => cast.Definition is { } spell && !AnnouncedTokenPolicy.WorthCasting(cast.Game, cast.Card, spell, cast.Alternative);
}
