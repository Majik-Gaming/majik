using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;

namespace Majik.Core.Players.Agents;

/// <summary>Value the visible graveyard cards and the life loss the exile could produce.</summary>
public static class GraveyardExileTargetPolicy
{
    // More than any graveyard is worth: a player the loss puts at 0 life is out (CR 704.5a).
    private const double Wins = 1000;

    private static double? Worth(TargetRequest request, Player self, object candidate)
    {
        var (effect, slot) = TargetEffect.InstructionOf(request.Effect, request, request.RequirementIndex);
        if (effect is not EffectDef.ExileGraveyard { Then: EffectDef.LoseLife
            { Who: LifeLosers.EachOpponent, Amount: QuantityDef.ExiledGraveyardCount count } } exile
            || exile.TargetSlot != slot || candidate is not Player target) return null;

        var yard = target.Zones.Graveyard.CardsView;
        var matching = 0;
        var reusable = 0;
        foreach (var card in yard)
        {
            if (card is Permanent { IsToken: true }) continue;
            if (count.Includes(CardTypeRules.Mask(CurrentCharacteristics.Types(card)))) matching++;
            if (GraveyardHateActivationPolicy.UsableFromGraveyard(card)) reusable++;
        }

        // Denial and the cost of giving up one's own cards depend most on what can be reused.
        var yardValue = reusable + yard.Count * 0.5;
        var defeated = 0;
        if (matching > 0 && self.Game is { } game)
            foreach (var opponent in ContextOpponents.Of(game.Players, self))
                if (opponent.LifeTotal <= matching) defeated++;
        return defeated * Wins + matching + (ContextOpponents.AreOpposed(self, target) ? yardValue : -yardValue);
    }

    public static IReadOnlyList<object>? Pick(Player self, TargetRequest request)
    {
        if (request.LegalCandidates.Count == 0 || Worth(request, self, request.LegalCandidates[0]) is not { } bestWorth)
            return null;
        var best = request.LegalCandidates[0];
        for (var i = 1; i < request.LegalCandidates.Count; i++)
        {
            var candidate = request.LegalCandidates[i];
            if (Worth(request, self, candidate) is { } worth && (worth > bestWorth
                || worth == bestWorth && ReferenceEquals(best, self) && candidate is Player opponent
                    && ContextOpponents.AreOpposed(self, opponent)))
                (best, bestWorth) = (candidate, worth);
        }

        if (request.CopyRetarget is { CurrentTargets: [var original] }
            && Worth(request, self, original) is { } currentWorth && currentWorth >= bestWorth)
            return [];
        return [best];
    }
}
