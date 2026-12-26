using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players;

namespace Majik.Bot.Heuristic;

/// <summary>
/// Scry/surveil ordering heuristic. Keeps lands on top when mana-light and
/// pushes them to the bottom (or graveyard) when mana-flooded; mirrors the
/// inverse for spells.
/// </summary>
public static class ScrySurveilPolicy
{
    private const int FloodedThreshold = 5;
    private const int ScrewedThreshold = 2;

    public static ScryAction.ScryDecision Scry(
        GameContext ctx, Player self, IReadOnlyList<ICard> peeked)
    {
        var lands = self.Zones.Battlefield.GetCards().OfType<Land>().Count();
        var toBottom = new List<ICard>();
        var topOrder = new List<ICard>();
        foreach (var card in peeked)
        {
            var isLand = card is Land;
            if (isLand && lands >= FloodedThreshold) toBottom.Add(card);
            else if (!isLand && lands < ScrewedThreshold) toBottom.Add(card);
            else topOrder.Add(card);
        }
        return new ScryAction.ScryDecision(toBottom, topOrder);
    }

    /// <summary>
    /// CR 401.4 — "look at the top cards of your library, then put them back
    /// in any order" (#5212): not a scry, so nothing goes to the bottom. The
    /// cards the scry heuristic would keep go first (on top), then the ones it
    /// would bottom, each group in the order looked at.
    /// </summary>
    public static IReadOnlyList<ICard> ReorderOwnTop(Player self, IReadOnlyList<ICard> peeked)
    {
        var lands = LandCount(self);
        return peeked.Where(card => WantsOnTop(card, lands)).Concat(peeked.Where(card => !WantsOnTop(card, lands))).ToList();
    }

    internal static bool ShouldShuffle(Player self, ICard? knownTop) =>
        knownTop is not null && self.Zones.Library.Count > 1 && !WantsOnTop(knownTop, LandCount(self));

    private static int LandCount(Player self) => self.Zones.Battlefield.CardsView.OfType<Land>().Count();

    private static bool WantsOnTop(ICard card, int lands) =>
        card is Land ? lands < FloodedThreshold : lands >= ScrewedThreshold;

    public static SurveilAction.SurveilDecision Surveil(
        GameContext ctx, Player self, IReadOnlyList<ICard> peeked)
    {
        var lands = self.Zones.Battlefield.GetCards().OfType<Land>().Count();
        var toGraveyard = new List<ICard>();
        var topOrder = new List<ICard>();
        foreach (var card in peeked)
        {
            if (card is Land && lands >= FloodedThreshold) toGraveyard.Add(card);
            else topOrder.Add(card);
        }
        return new SurveilAction.SurveilDecision(toGraveyard, topOrder);
    }
}
