using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Mana;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.Costs;

/// <summary>
/// CR 601.2g â€” a creature tapped for mana cannot attack or block while it stays
/// tapped, so a payment that will be made or shown taps other sources first
/// (<see cref="CreatureRank"/>). The search and its ranking are not changed: a
/// selection that already pays is replaced by the same search's answer without one
/// of its creatures, and only where nothing else is given up.
/// </summary>
public sealed partial class ManaPaymentResolver
{
    private List<IManaAbility> KeepCreatures(Player payer,
        IReadOnlyList<(ICard Card, IReadOnlyList<IManaAbility> Abilities)> candidates, List<IManaAbility> selection,
        ManaSpendContext? spend,
        Func<IReadOnlyList<(ICard Card, IReadOnlyList<IManaAbility> Abilities)>?, List<IManaAbility>?> select)
    {
        // Most payments tap no creature: nothing more is read for them.
        if (!selection.Exists(a => a.Source is Permanent p && p.IsEffectivelyCreature())) return selection;

        var ranks = candidates.ToDictionary(c => c.Card, c => CreatureRank(c.Card, payer),
            (IEqualityComparer<ICard>)ReferenceEqualityComparer.Instance);
        var first = selection;
        var without = new HashSet<ICard>(ReferenceEqualityComparer.Instance);
        while (true)
        {
            var used = selection.Select(a => (ICard)a.Source).Distinct<ICard>(ReferenceEqualityComparer.Instance).ToList();
            var spare = candidates.Where(c => !without.Contains(c.Card) && !used.Contains(c.Card, ReferenceEqualityComparer.Instance))
                .Select(c => ranks[c.Card]).DefaultIfEmpty(int.MaxValue).Min();
            // Equal creatures give equal answers: one of them is asked about.
            var asked = new HashSet<(string, int)>();
            List<IManaAbility>? better = null;
            foreach (var creature in used.Where(card => ranks[card] > spare).OrderByDescending(card => ranks[card]))
            {
                if (!asked.Add((creature.Name, ranks[creature]))) continue;
                var rest = candidates.Where(c => !without.Contains(c.Card) && !ReferenceEquals(c.Card, creature)).ToList();
                if (select(rest) is not { } other || Tapped(other, ranks).CompareTo(Tapped(selection, ranks)) >= 0
                    || !GivesUpNothing(candidates, first, other, spend)) continue;
                better = other;
                without.Add(creature);
                break;
            }
            if (better is null) return selection;
            selection = better;
        }
    }

    // How many creatures of each rank are tapped, the most useful first: less is better.
    private static (int, int, int) Tapped(List<IManaAbility> selection, Dictionary<ICard, int> ranks)
    {
        var tapped = selection.Select(a => (ICard)a.Source).Distinct<ICard>(ReferenceEqualityComparer.Instance)
            .Select(card => ranks[card]).ToList();
        return (tapped.Count(rank => rank == 3), tapped.Count(rank => rank == 2), tapped.Count(rank => rank == 1));
    }

    // Whether `other` costs no more than `first` beyond tapping (#4075, no further sacrifice), uses as much mana
    // that affects the spell (#4384), and leaves as many untapped sources of each color.
    private static bool GivesUpNothing(IReadOnlyList<(ICard Card, IReadOnlyList<IManaAbility> Abilities)> candidates,
        List<IManaAbility> first, List<IManaAbility> other, ManaSpendContext? spend)
    {
        static List<int> Costs(List<IManaAbility> steps) =>
            steps.Where(a => !IsFree(a)).Select(CostRank).OrderByDescending(rank => rank).ToList();
        var (were, are) = (Costs(first), Costs(other));
        if (are.Count > were.Count || are.Where((rank, i) => rank > were[i]).Any()) return false;
        var givenUp = first.Where(a => a.CostSacrificesOrDiscards).Select(a => ((ICard)a.Source).Name).ToList();
        if (!other.Where(a => a.CostSacrificesOrDiscards).All(a => givenUp.Remove(((ICard)a.Source).Name))) return false;
        if (other.Count(a => GivesRider(a, spend)) < first.Count(a => GivesRider(a, spend))) return false;

        int Left(List<IManaAbility> steps, ManaColor color) => candidates.Count(c =>
            !steps.Exists(a => ReferenceEquals(a.Source, c.Card))
            && c.Abilities.Any(a => ProjectedManaAbility.UnitsOf(a).Any(u => u.Color == color && u.Restriction is null)));
        // CR 105.1 — the five colors.
        return ManaTypes.Where(type => type != ManaColor.Colorless).All(color => Left(other, color) >= Left(first, color));
    }
}
