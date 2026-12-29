namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class HoldCountedDamageCast() : CastHold(95, 95)
{
    internal override bool Holds(ref CastHoldQuestion cast) =>
        cast.Definition is { } spell && CountedDamageWorth.HoldsSpell(cast.Game, cast.Card, spell);
}
