using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Mana;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.Costs;

/// <summary>
/// CR 601.2g — a creature tapped for mana cannot attack or block while it stays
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

        // One search with the lowest rank first: among payments of as few sources it finds the one that taps those. Within
        // a rank, first the sources that make no color the tapped creatures do not, then those that make less, so that
        // what stays untapped can do as much (LeavesAsMuch): a Forest for Llanowar Elves, not a Taiga or a Sol Ring.
        var spared = selection.Where(a => ranks[(ICard)a.Source] > spare)
            .Aggregate(0, (types, a) => types | TypesOf(candidates.First(c => ReferenceEquals(c.Card, a.Source)).Abilities));
        var ordered = candidates.OrderBy(c => ranks[c.Card])
            .ThenBy(c => System.Numerics.BitOperations.PopCount((uint)(TypesOf(c.Abilities) & ~spared & Colors)))
            .ThenBy(c => c.Abilities.Max(a => ProjectedManaAbility.UnitsOf(a).Count)).ToList();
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
                || !GivesUpNothing(payer, candidates, first, other, spend)) return false;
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
    // that affects the spell (#4384), takes no more damage from mana triggers, and leaves as much untapped.
    private static bool GivesUpNothing(Player payer,
        IReadOnlyList<(ICard Card, IReadOnlyList<IManaAbility> Abilities)> candidates, List<IManaAbility> first, List<IManaAbility> other,
        ManaSpendContext? spend)
    {
        static List<int> Costs(List<IManaAbility> steps) =>
            steps.Where(a => !CostsNothing(a)).Select(CostRank).OrderByDescending(rank => rank).ToList();
        var (were, are) = (Costs(first), Costs(other));
        if (are.Count > were.Count || are.Where((rank, i) => rank > were[i]).Any()) return false;
        var givenUp = first.Where(a => a.CostSacrificesOrDiscards).Select(a => ((ICard)a.Source).Name).ToList();
        if (!other.Where(a => a.CostSacrificesOrDiscards).All(a => givenUp.Remove(((ICard)a.Source).Name))) return false;
        if (other.Count(a => GivesRider(a, spend)) < first.Count(a => GivesRider(a, spend))) return false;

        // CR 605.1b — a trigger on the tap can deal damage too (Overabundance, for a land).
        static int Damage(List<IManaAbility> steps) =>
            steps.Sum(a => a is ProjectedManaAbility projected ? projected.Bundle.DamageSources?.Sum(hit => hit.Amount) ?? 0 : 0);
        return Damage(other) <= Damage(first) && LeavesAsMuch(payer, candidates, first, other);
    }

    // CR 105.1 — the five colors, one bit each; then colorless and snow mana.
    private const int Colors = 0b1_1111, ColorlessType = 1 << 5, SnowType = 1 << 6;

    private static int TypesOf(ManaUnit unit) =>
        (unit.Color <= ManaColor.Green ? 1 << (int)unit.Color : ColorlessType) | (unit.Snow ? SnowType : 0);

    private static int TypesOf(IEnumerable<IManaAbility> abilities) =>
        abilities.SelectMany(ProjectedManaAbility.UnitsOf).Aggregate(0, (types, unit) => types | TypesOf(unit));

    /// <summary>
    /// Whether what <paramref name="other"/> leaves untapped pays a later cost at least as well as what
    /// <paramref name="first"/> leaves: the sources only `first` taps are compared with those only `other` taps. In all
    /// they make no less mana (a Sol Ring is not tapped for {1} to keep Llanowar Elves), and for every set of colors there
    /// are as many sources, and as much mana, able to pay a symbol of the set. Sets and not single colors: a Forest and a
    /// Mountain pay {R}{G}, a Taiga and a Wastes do not. Restricted mana (CR 106.6) counts for its own restriction only.
    /// {C} and {S} (CR 107.4c, 107.4h) count as colors do while a card in the payer's hand or command zone has one.
    /// </summary>
    private static bool LeavesAsMuch(Player payer,
        IReadOnlyList<(ICard Card, IReadOnlyList<IManaAbility> Abilities)> candidates, List<IManaAbility> first, List<IManaAbility> other)
    {
        static bool Uses(List<IManaAbility> steps, ICard card) => steps.Exists(a => ReferenceEquals(a.Source, card));
        // Each source as its abilities, each as the mana it makes and the mana it costs.
        List<List<(List<(int Types, SpendRestriction? Only)> Units, int Price)>> OnlyIn(List<IManaAbility> steps, List<IManaAbility> without) =>
            candidates.Where(c => Uses(steps, c.Card) && !Uses(without, c.Card))
                .Select(c => c.Abilities.Select(a => (ProjectedManaAbility.UnitsOf(a).Select(u => (TypesOf(u), u.Restriction)).ToList(),
                    a.ExtraCost?.Mana?.CheapestTotal ?? 0)).ToList()).ToList();
        var (left, tapped) = (OnlyIn(first, other), OnlyIn(other, first));

        var later = payer.Zones.Hand.GetCards().Concat(payer.Zones.Command.GetCards()).OfType<Card>().Select(c => c.ManaCostValue).ToList();
        var types = Colors | (later.Exists(c => c.Colorless > 0) ? ColorlessType : 0) | (later.Exists(c => c.Snow > 0) ? SnowType : 0);
        foreach (var only in left.Concat(tapped).SelectMany(abilities => abilities).SelectMany(a => a.Units).Select(u => u.Only)
                     .Append(null).Distinct().ToList())
        {
            bool Counts((int Types, SpendRestriction? Only) unit) => unit.Only is null || unit.Only.Equals(only);
            int Mana(List<List<(List<(int Types, SpendRestriction? Only)> Units, int Price)>> sources) =>
                sources.Sum(abilities => abilities.Max(a => Math.Max(0, a.Units.Count(Counts) - a.Price)));
            if (Mana(left) < Mana(tapped)) return false;
            for (var set = 1; set <= types; set++)
            {
                if ((set & ~types) != 0) continue;
                (int Sources, int Mana) Paying(List<List<(List<(int Types, SpendRestriction? Only)> Units, int Price)>> sources)
                {
                    var most = sources.Select(abilities => abilities.Max(a => a.Units.Count(u => (u.Types & set) != 0 && Counts(u)))).ToList();
                    return (most.Count(mana => mana > 0), most.Sum());
                }
                var (has, needs) = (Paying(left), Paying(tapped));
                if (has.Sources < needs.Sources || has.Mana < needs.Mana) return false;
            }
        }
        return true;
    }
}
