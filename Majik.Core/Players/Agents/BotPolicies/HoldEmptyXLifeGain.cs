using Majik.Core.Definitions;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class HoldEmptyXLifeGain() : CastHold(85, 85)
{
    internal override bool Holds(ref CastHoldQuestion cast) =>
        cast.Definition is { XInManaCost: true, Effect: EffectDef.GainLife { Who: Drawers.Target, Amount: QuantityDef.X } } definition
        && !ShieldAndLifeX.BenefitsSelf(cast.Game, cast.Card, definition,
            ShieldAndLifeX.Largest(cast.Game, cast.Card, definition, cast.Alternative, cast.Additional));
}
