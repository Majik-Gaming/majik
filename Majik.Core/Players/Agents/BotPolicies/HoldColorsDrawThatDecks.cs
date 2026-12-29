using Majik.Core.Definitions;
using Majik.Core.Payments;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>CR 704.5b. A spell with a count that the payment cannot keep safe stays in hand.</summary>
internal sealed class HoldColorsDrawThatDecks() : CastHold(145)
{
    internal override bool Holds(ref CastHoldQuestion cast)
    {
        if (cast.Definition is not { } printed || !CastManaDrawForecast.Reads(printed.Effect)) return false;
        var forecast = CastManaDrawForecast.BeforePayment(printed, cast.Game, cast.Self, cast.Card, free: false,
            cast.Alternative, cast.Additional);
        return forecast?.Effect is EffectDef.Sequence { Steps: [EffectDef.Draw { Count: QuantityDef.Fixed draws }, _] }
            && draws.Value > CastManaDrawPolicy.DrawsLeft(cast.Game, cast.Self);
    }
}
