using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Payments;
using Majik.Core.Targeting;
using Majik.Core.Zones;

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

    // CR 608.2h: the board can still change, but the bot uses the current greatest mana value
    // to avoid paying for a draw of zero or drawing through its next draw step.
    internal static bool GreatestManaDrawIsUnwise(EffectDef? effect, GameContext game, ICard card) =>
        effect is EffectDef.Draw { Count: QuantityDef.InView { Expression: Quantity.GreatestManaValueOf } amount }
        && AmountForecast.For(amount, game.Self, card as Card) is int count
        && (count <= 0 || PairedDrawPolicy.Expected(game.Self, count) > CastManaDrawPolicy.DrawsLeft(game, game.Self));

    // CR 608.2c, 701.23d, 704.5b. The search precedes the draw; count only the cards it must find. A
    // search restriction reduces the part that can be seen, even if the rest of the library holds cards.
    internal static bool? SearchDrawSafety(EffectDef? effect, GameContext game, ICard source)
    {
        if (effect is not EffectDef.Sequence sequence || !HasSearchBeforeDraw(sequence, false).DrawsAfterSearch) return null;
        if (game.Self.Replacements?.SavesFromEmptyLibrary(game.Self) == true) return true;
        var self = game.Self;
        var left = self.Zones.Library.Count;
        var drawn = 0;
        var probe = new LibraryTakeProbe(self, source, 0, game, [], DrawsOnly: true);
        return !StepsDeck(sequence);

        bool StepsDeck(EffectDef.Sequence joined)
        {
            for (var i = 0; i < joined.Steps.Count; i++)
            {
                var step = joined.Steps[i];
                if (IsCompulsorySearch(step) && step is EffectDef.SearchForLands search)
                {
                    var zones = LandSearchRider.AvailableZones(self, search.Zones, out var limit);
                    if (zones != 0)
                    {
                        var count = search.Amount?.Evaluate(probe.Context()) ?? search.Count;
                        left -= Math.Min(Math.Max(0, count), Math.Min(left, limit ?? left));
                    }
                    continue;
                }
                if (step is EffectDef.Sequence inner)
                {
                    if (StepsDeck(inner)) return true;
                    continue;
                }
                var takes = step is EffectDef.PlayersDraw { MayDraw: true } ? 0 : step.CardsTakenFromLibrary(probe, self);
                var draws = PairedDrawPolicy.Expected(self, takes, drawn);
                if (draws > left) return true;
                left -= draws;
                drawn += draws;
            }
            return false;
        }
    }

    private static (bool Searches, bool DrawsAfterSearch) HasSearchBeforeDraw(EffectDef.Sequence sequence, bool searches)
    {
        for (var i = 0; i < sequence.Steps.Count; i++)
        {
            var step = sequence.Steps[i];
            if (searches && step is EffectDef.Draw or EffectDef.PlayersDraw { MayDraw: false }) return (true, true);
            if (IsCompulsorySearch(step)) searches = true;
            if (step is EffectDef.Sequence inner)
            {
                var result = HasSearchBeforeDraw(inner, searches);
                if (result.DrawsAfterSearch) return result;
                searches = result.Searches;
            }
        }
        return (searches, false);
    }

    private static bool IsCompulsorySearch(EffectDef effect) =>
        effect is EffectDef.SearchForLands { Zones: SearchZones.Library, Searchers: LibrarySearchers.You,
            May: false, LetsYouStop: false, To: not FoundLandsGo.TopAfterShuffle };

    internal override bool Holds(ref CastHoldQuestion cast)
    {
        if (cast.Definition is not { } printed) return false;
        if (DrawsOut(printed.Effect, cast.Self)
            || NamedDrawLeavesTooFew(printed.Effect, cast.Game, cast.Card)
            || GreatestManaDrawIsUnwise(printed.Effect, cast.Game, cast.Card)) return true;
        if (!CastManaDrawForecast.Reads(printed.Effect)) return false;
        var forecast = CastManaDrawForecast.BeforePayment(printed, cast.Game, cast.Self, cast.Card, free: false,
            cast.Alternative, cast.Additional);
        return forecast?.Effect is EffectDef.Sequence { Steps: [EffectDef.Draw { Count: QuantityDef.Fixed draws }, _] }
            && draws.Value > CastManaDrawPolicy.DrawsLeft(cast.Game, cast.Self);
    }
}

internal sealed class HoldUnsafeSearchAndDraw() : CastHold(146, 146)
{
    internal override bool Holds(ref CastHoldQuestion cast) =>
        HoldDrawThatDecks.SearchDrawSafety(cast.Definition?.Effect, cast.Game, cast.Card) == false;
}
