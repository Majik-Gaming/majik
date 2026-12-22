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
/// selection that already pays is replaced by the same search's answer with the
/// sources in rank order, and only where nothing else is given up.
/// </summary>
public sealed partial class ManaPaymentResolver
{
    /// <summary>A selection that took more states than this to find stands as it is: asking again would cost
    /// as much again, and keeping it costs a creature, never a payment.</summary>
    private const int PreferenceStates = 512;

    private List<IManaAbility> KeepCreatures(Player payer,
        IReadOnlyList<(ICard Card, IReadOnlyList<IManaAbility> Abilities)> candidates, List<IManaAbility> selection,
        ManaSpendContext? spend,
        Func<IReadOnlyList<(ICard Card, IReadOnlyList<IManaAbility> Abilities)>?, List<IManaAbility>?> select)
    {
        // Most payments tap no creature: nothing more is read for them.
        if (!selection.Exists(a => a.Source is Permanent p && p.IsEffectivelyCreature())) return selection;

        var ranks = candidates.ToDictionary(c => c.Card, c => CreatureRank(c.Card, payer),
            (IEqualityComparer<ICard>)ReferenceEqualityComparer.Instance);
        var spare = Spare(selection);
        if (!selection.Exists(a => ranks[(ICard)a.Source] > spare)) return selection;

        // One search with the lowest rank first: among payments of as few sources it finds the one that taps those.
        var ordered = candidates.OrderBy(c => ranks[c.Card]).ToList();
        var first = selection;
        Take(select(ordered));
        // The search takes the fewest sources, and tries a source whose output reads the board in its own order. So
        // also ask without every creature above each rank, lowest first: one search for a rank, not one a creature.
        foreach (var limit in ranks.Values.Distinct().Order())
        {
            if (limit >= selection.Max(a => ranks[(ICard)a.Source])) break;
            if (Take(select(ordered.Where(c => ranks[c.Card] <= limit).ToList()))) break;
        }
        return selection;

        // The lowest rank of a source the selection does not use.
        int Spare(List<IManaAbility> used) => candidates.Where(c => !used.Exists(a => ReferenceEquals(a.Source, c.Card)))
            .Select(c => ranks[c.Card]).DefaultIfEmpty(int.MaxValue).Min();

        bool Take(List<IManaAbility>? other)
        {
            if (other is null || Tapped(other, ranks).CompareTo(Tapped(selection, ranks)) >= 0
                || !GivesUpNothing(candidates, first, other, spend)) return false;
            selection = other;
            return true;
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
