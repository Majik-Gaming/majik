using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Targeting;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class HoldUnsafeSearchAndDraw() : CastHold(146, 146)
{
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

    internal override bool Holds(ref CastHoldQuestion cast) =>
        SearchDrawSafety(cast.Definition?.Effect, cast.Game, cast.Card) == false;
}
