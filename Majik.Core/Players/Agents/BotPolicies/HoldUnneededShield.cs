using Majik.Core.Definitions;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>A shield against a chosen source waits for damage it would stop (CR 609.7a, 615.8).</summary>
internal sealed class HoldUnneededShield() : CastHold(85, 85)
{
    internal override bool Holds(ref CastHoldQuestion cast) =>
        cast.Definition is { Effect: EffectDef.PreventNextFromChosenSource shield }
        && ChosenSourceShieldWorth.Of(cast.Game, shield, cast.Card) == 0;
}
