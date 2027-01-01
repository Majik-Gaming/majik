using Majik.Core.Definitions;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class HoldEmptyXLifeGain() : CastHold(85, 85)
{
    internal override bool Holds(ref CastHoldQuestion cast)
    {
        if (cast.Definition is not { XInManaCost: true, Effect: EffectDef.GainLife
                { Who: Drawers.Target, Amount: QuantityDef.X } } definition) return false;
        var x = ShieldAndLifeX.Largest(cast.Game, cast.Card, definition, cast.Alternative, cast.Additional);
        // Save a scalable life spell for a larger gain when one life is all it buys and life is not low.
        return !ShieldAndLifeX.BenefitsSelf(cast.Game, cast.Card, definition, x,
            minimumGain: LifeLossRule.IsLow(cast.Self) ? 1 : 2);
    }
}
