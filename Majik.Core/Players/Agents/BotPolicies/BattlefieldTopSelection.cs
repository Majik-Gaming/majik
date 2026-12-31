using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Rules;
using Majik.Core.Services;
using Majik.Core.StateMachine;

namespace Majik.Core.Players.Agents.BotPolicies;

internal static class BattlefieldTopSelection
{
    internal static bool IsTheMoment(GameContext game, EffectDef.LookAssignments look)
    {
        if (game.CurrentPhase is null || ObjectCostActivationPolicy.BeforeOwnTurn(game.Self, game)) return true;
        if (game.CurrentPhase != StepStateType.DeclareAttackers || look.Entry != EffectDef.BattlefieldEntry.Untapped
            || CombatStatus.Of(game.Self) is not { } combat) return false;
        return CombatStatus.AttackingCreatures(game.Self).Any(attacker => combat.DefendingPlayerOf(attacker) == game.Self);
    }

    // The prefix is unknown when the ability is offered or the spell is cast.
    internal static int Forecast(EffectDef.LookAssignments look, Player player, int kept)
    {
        var shown = Math.Min(player.Zones.Library.Count, look.Count.Printed ?? 3);
        var expected = Math.Min(kept, look.RestrictsKinds ? (shown + 2) / 3 : shown);
        return expected * 2 * CreatureSacrificeActivationPolicy.PointsPerCard;
    }

    // The same judgement for an instruction that takes one card, which is asked as a single library or revealed pick.
    internal static bool TryPickOne(GameContext? game, IReadOnlyList<ICard> eligible, bool optional, out ICard? pick)
    {
        pick = null;
        if (game?.LibraryDistribution is not { ToBattlefield: true, FromTop: true }) return false;
        pick = Choose(game.Self, new ChoiceRequest(ChoiceKind.PickN, "", Min: optional ? 0 : 1, Max: 1, Candidates: eligible))
            .OfType<ICard>().FirstOrDefault();
        return true;
    }

    internal static IReadOnlyList<object> Choose(Player player, ChoiceRequest request)
    {
        var cards = request.Candidates.OfType<ICard>().ToArray();
        var legends = player.Zones.Battlefield.CardsView.OfType<Permanent>()
            .Where(card => card.IsPresentOnBattlefield && CurrentCharacteristics.HasSupertype(card, CardSupertype.Legendary))
            .Select(card => card.Name).ToHashSet(StringComparer.Ordinal);
        var choices = new List<(ICard Card, int Value, int Price)>();
        var otherLegends = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var card in cards)
        {
            if (!HandEntryPolicy.Worth(card) || !WorthAura(card, player)) continue;
            var value = SacrificeTradePolicy.Value(card);
            if (OutsideCardPolicy.IsLand(card)) value = Math.Max(value, 1) + CreatureSacrificeActivationPolicy.PointsPerCard;
            var choice = (card, value, SpellManaValue.Of(card));
            if (CurrentCharacteristics.HasSupertype(card, CardSupertype.Legendary))
            {
                if (legends.Contains(card.Name)) continue;
                if (otherLegends.TryGetValue(card.Name, out var index))
                {
                    if (choices[index].Value < value) choices[index] = choice;
                    continue;
                }
                otherLegends.Add(card.Name, choices.Count);
            }
            choices.Add(choice);
        }

        if (request.Min > 0 && choices.Count == 0) return cards.Take(request.Min).ToArray();
        if (request.LibraryManaBudget is not { } budget)
            return choices.OrderByDescending(choice => choice.Value).Take(request.Max).Select(choice => choice.Card).ToArray();

        // A bounded knapsack: one pass through the offered cards for each printed count and total.
        var totalLimit = (int)Math.Min(budget.Total, choices.Sum(choice => (long)choice.Price));
        var best = new Pick?[Math.Min(request.Max, choices.Count) + 1, totalLimit + 1];
        best[0, 0] = new(0, null, null);
        var result = best[0, 0]!;
        foreach (var (card, value, price) in choices)
        {
            for (var count = best.GetLength(0) - 1; count > 0; count--)
                for (var total = totalLimit; total >= price; total--)
                {
                    if (best[count - 1, total - price] is not { } previous
                        || best[count, total] is { } existing && existing.Value >= previous.Value + value) continue;
                    var pick = new Pick(previous.Value + value, card, previous);
                    best[count, total] = pick;
                    if (result.Value < pick.Value) result = pick;
                }
        }
        var selected = new List<ICard>();
        for (var pick = result; pick.Card is { } card; pick = pick.Previous!) selected.Add(card);
        selected.Reverse();
        return selected;
    }

    private static bool WorthAura(ICard card, Player player) => ZoneService.HasAuraEntryHost(card, player, host =>
    {
        var controller = host as Player ?? (host as Permanent)?.Controller;
        return controller is null || (controller == player) == ((host is Player
            ? TargetEffect.PlayerAuraPolarity(card) : TargetEffect.PermanentAuraPolarity(card)) != TargetPolarity.Harmful);
    });

    private sealed record Pick(int Value, ICard? Card, Pick? Previous);
}
