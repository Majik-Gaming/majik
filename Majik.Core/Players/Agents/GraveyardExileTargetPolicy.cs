using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents;

/// <summary>Value the visible graveyard cards and the life loss the exile could produce.</summary>
public static class GraveyardExileTargetPolicy
{
    // More than any graveyard is worth: a player the loss puts at 0 life is out (CR 704.5a).
    private const double Wins = 1000;

    private static double? Worth(TargetRequest request, Player self, object candidate)
    {
        var (effect, slot) = TargetEffect.InstructionOf(request.Effect, request, request.RequirementIndex);
        if (effect is not EffectDef.ExileFromGraveyards { What: GraveyardCards.TargetPlayers { Slot: var targetSlot }, Then: EffectDef.LoseLife
            { Who: LifeLosers.EachOpponent, Amount: QuantityDef.ExiledGraveyardCount count } }
            || targetSlot != slot || candidate is not Player target) return null;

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
        var (effect, slot) = TargetEffect.InstructionOf(request.Effect, request, request.RequirementIndex);
        if (ForSlot(effect, slot)) return PickExile(self, request);
        if (effect is EffectDef.Instructions sequence)
            foreach (var step in sequence.Steps)
                if (ForSlot(step, slot)) return PickExile(self, request);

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

    private static bool ForSlot(EffectDef? effect, int slot) => effect is EffectDef.ExileFromGraveyards { Then: null } exile
        && (exile.What switch
        {
            GraveyardCards.Target cards => cards.Slot == slot,
            GraveyardCards.TargetPlayers players => players.Slot == slot,
            _ => false,
        });

    /// <summary>The graveyard cards an opponent's spell or ability on the stack targets.</summary>
    internal static HashSet<ICard> Endangered(Player self)
    {
        var endangered = new HashSet<ICard>(ReferenceEqualityComparer.Instance);
        if (self.Game is { } game)
            foreach (var entry in game.Services.Stack.GetAll())
            {
                if (!ContextOpponents.AreOpposed(self, entry.Controller)) continue;
                var targets = Stack.StackEntry.Unwrap(entry) switch
                {
                    Spells.Spell spell => spell.ChosenTargets.AsEnumerable(),
                    Abilities.TriggeredAbility ability => ability.ChosenTargets.SelectMany(slot => slot),
                    Abilities.ActivatedAbility ability => ability.ChosenTargets.SelectMany(slot => slot),
                    _ => [],
                };
                foreach (var card in targets.OfType<ICard>())
                    if (card.Zone == ZoneType.Graveyard) endangered.Add(card);
            }

        return endangered;
    }

    private static IReadOnlyList<object> PickExile(Player self, TargetRequest request)
    {
        var endangered = Endangered(self);

        double CardWorth(ICard card) => card is Permanent { IsToken: true } ? 0
            : 1 + (GraveyardHateActivationPolicy.UsableFromGraveyard(card) ? 4 : 0)
                + (endangered.Contains(card) ? 30 : 0);

        double Score(object candidate) => candidate switch
        {
            ICard { Owner: { } owner } card => ContextOpponents.AreOpposed(self, owner) ? CardWorth(card) : -CardWorth(card),
            Player player when ContextOpponents.AreOpposed(self, player) => player.Zones.Graveyard.CardsView.Sum(CardWorth),
            Player player => -player.Zones.Graveyard.CardsView.Sum(CardWorth),
            _ => 0,
        };

        var ranked = request.LegalCandidates.Select(candidate => (Candidate: candidate, Worth: Score(candidate)))
            .OrderByDescending(pair => pair.Worth)
            .ThenByDescending(pair => pair.Candidate is Player player && ContextOpponents.AreOpposed(self, player))
            .ToArray();
        var groups = request.SameGraveyard
            ? ranked.GroupBy(pair => (pair.Candidate as ICard)?.Owner).Select(group => group.AsEnumerable())
            : [ranked.AsEnumerable()];
        var count = request.CopyRetarget is null ? request.MinTargets : request.MaxTargets;
        var best = groups.Select(group => group.Take(request.MaxTargets)
                .Where((pair, index) => index < count || pair.Worth > 0).ToArray())
            .Where(group => group.Length >= count)
            .OrderByDescending(group => group.Sum(pair => pair.Worth)).FirstOrDefault();
        if (best is null || request.CopyRetarget is { } copy
            && copy.CurrentTargets.Sum(Score) >= best.Sum(pair => pair.Worth)) return [];
        return [.. best.Select(pair => pair.Candidate)];
    }
}
