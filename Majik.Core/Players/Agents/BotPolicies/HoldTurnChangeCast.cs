namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class HoldTurnChangeCast() : CastHold(100)
{
    internal override bool Holds(ref CastHoldQuestion cast)
        => cast.Definition is { } spell && TurnChangePolicy.HoldsSpell(spell, cast.Card, cast.Self, cast.Game);
}
