using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Payments;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>CR 704.5b. Hold an unsafe draw, whether the count is printed or set by the payment.</summary>
internal sealed class HoldDrawThatDecks() : CastHold(145)
{
    // CR 121.4, 614.11 — drawing cards and losing life does not help if a mandatory draw loses the game.
    internal static bool DrawsOut(EffectDef? effect, Player self) =>
        effect is EffectDef.Sequence
        {
            Steps: [EffectDef.Draw { Count: QuantityDef.Fixed draws }, EffectDef.LoseLife { Who: LifeLosers.You }],
        } && draws.Value > self.Zones.Library.Count
            && PairedDrawPolicy.Expected(self, draws.Value) > self.Zones.Library.Count
            && self.Replacements?.SavesFromEmptyLibrary(self) != true;

    internal static bool NamedDrawLeavesTooFew(EffectDef? effect, GameContext game, ICard card) =>
        card is Card spell && effect is EffectDef.Sequence
        {
            Steps: [EffectDef.Draw { Count: QuantityDef.Fixed first },
                EffectDef.Draw { Count: QuantityDef.InView { CountsNamedGraveyardCards: true } later }],
        } && PairedDrawPolicy.Expected(game.Self, first.Value + later.ForCast(game.Self, spell))
            > CastManaDrawPolicy.DrawsLeft(game, game.Self);

    internal override bool Holds(ref CastHoldQuestion cast)
    {
        if (cast.Definition is not { } printed) return false;
        if (DrawsOut(printed.Effect, cast.Self) || NamedDrawLeavesTooFew(printed.Effect, cast.Game, cast.Card)) return true;
        if (!CastManaDrawForecast.Reads(printed.Effect)) return false;
        var forecast = CastManaDrawForecast.BeforePayment(printed, cast.Game, cast.Self, cast.Card, free: false,
            cast.Alternative, cast.Additional);
        return forecast?.Effect is EffectDef.Sequence { Steps: [EffectDef.Draw { Count: QuantityDef.Fixed draws }, _] }
            && draws.Value > CastManaDrawPolicy.DrawsLeft(cast.Game, cast.Self);
    }
}
