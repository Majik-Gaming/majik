namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class HoldGraveyardReturnCast() : CastHold(75)
{
    internal override bool Holds(ref CastHoldQuestion cast) =>
        cast.Definition is { } spell && GraveyardReturnPolicy.HoldsSpell(spell, cast.Card, cast.Game);
}
