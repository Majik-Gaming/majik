using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.ValueObjects;

namespace Majik.Core.Costs;

/// <summary>
/// CR 601.2g, 605.3a, 106.4 — the most mana a payment can still come to. A
/// source used once adds no more than the largest its abilities show when the
/// payment begins. A named plan, which uses every source, is bounded by that:
/// it is not searched past the point where the pool and the unused sources
/// cannot reach the cost, nor, once a plan is found, past the point where no
/// plan could cost less. Without the first, a Treasure's one mana being tried
/// before its two, the search finds out that too many gave one only at the end
/// of every mix. Nothing is cut that could reach or better a payment, so what is
/// refused is the same and the payment found is as good; of two that are equal,
/// the full search can come to the other first.
/// </summary>
public sealed partial class ManaPaymentResolver
{
    private static readonly AsyncLocal<bool> OutputBoundOff = new();

    /// <summary>Tests only: search on past a payment that can no longer be
    /// reached or bettered, on the current flow until disposed, to compare the answers.</summary>
    internal static IDisposable WithoutOutputBound()
    {
        var previous = OutputBoundOff.Value;
        OutputBoundOff.Value = true;
        return new Restore(() => OutputBoundOff.Value = previous);
    }

    private sealed class OutputBound
    {
        // Of one source: the most it adds beyond its price, the most of each
        // type, and the most it adds by an ability that is only a tap (null
        // when it has none).
        private readonly record struct Most(ICard Source, int Net, ManaCounts Types, int? TapNet);

        private readonly Most[] _sources;
        private readonly ManaCost _cost;

        private OutputBound(Most[] sources, ManaCost cost) => (_sources, _cost) = (sources, cost);

        /// <summary>Null when a source can be used again, anything could make more
        /// later than it shows now (<see cref="OpeningBoundsOutput"/>), or part of
        /// the cost is paid with objects (CR 702.51a, 702.66a): the mana alone need
        /// not then reach it.</summary>
        internal static OutputBound? On(IReadOnlyList<IReadOnlyList<IManaAbility>> options, SourceGroup[] groups,
            ManaCost cost, ManaSpendContext? spend, OpeningReads? openingReads, Func<IManaAbility, bool> onlyTaps)
        {
            if (NoGrouping || OutputBoundOff.Value || spend?.ObjectCosts is not null || groups.Length == 0) return null;
            foreach (var group in groups)
            {
                if (group.Repeated || ManaPaymentState.CanUseMoreThanOnce(group.Abilities)) return null;
                foreach (var ability in group.Abilities)
                    if (ManaPaymentState.IsOpaque(ability) || ManaPaymentState.HasOpaqueRead(ability)) return null;
            }
            // A source that leaves may be what held another's output down.
            if (groups[0].Abilities[0].Controller.Game is { } game && !game.Services.Triggers.ManaBonusesBoundedByProduction
                || MayChangeTheLands(groups.SelectMany(group => group.Abilities))
                || !OpeningBoundsOutput(options, openingReads))
                return null;
            return new(groups.Select(group => Of(group, onlyTaps)).ToArray(), cost);

            static Most Of(SourceGroup group, Func<IManaAbility, bool> onlyTaps)
            {
                var (net, types, tapNet) = (0, ManaCounts.None, (int?)null);
                foreach (var ability in group.Abilities)
                {
                    var made = ProjectedManaAbility.CountsOf(ability);
                    var adds = ProjectedManaAbility.UnitsOf(ability).Count - (ability.ExtraCost?.Mana?.CheapestTotal ?? 0);
                    net = Math.Max(net, adds);
                    if (onlyTaps(ability)) tapNet = Math.Max(tapNet ?? 0, adds);
                    foreach (var type in ManaTypes) types = types.Plus(type, Math.Max(0, made[type] - types[type]));
                }
                return new(group.Source, net, types, tapNet);
            }
        }

        /// <summary>The fewest of the sources still <paramref name="pending"/>
        /// that must use an ability that is more than a tap.</summary>
        internal int LeastSpending(ManaPaymentState state, IReadOnlyDictionary<ICard, int> pending)
        {
            var total = state.Pool.Units.Length;
            var forced = 0;
            List<int> gains = [];
            foreach (var source in _sources)
            {
                if (pending[source.Source] == 0) continue;
                if (source.TapNet is not { } tap)
                {
                    total += source.Net;
                    forced++;
                    continue;
                }
                total += tap;
                if (source.Net > tap) gains.Add(source.Net - tap);
            }
            var missing = _cost.CheapestTotal - total;
            gains.Sort((a, b) => b.CompareTo(a));
            for (var i = 0; i < gains.Count && missing > 0; i++, forced++) missing -= gains[i];
            return forced;
        }

        /// <summary>Whether the cost can still be paid from <paramref name="state"/>,
        /// whose mana the cost may spend is <paramref name="usable"/>, with the
        /// sources still <paramref name="pending"/>.</summary>
        internal bool CanReach(ManaPaymentState state, ManaCounts usable, IReadOnlyDictionary<ICard, int> pending)
        {
            var total = state.Pool.Units.Length;
            var reach = usable;
            foreach (var source in _sources)
            {
                if (pending[source.Source] == 0) continue;
                total += source.Net;
                reach = reach.Add(source.Types);
            }
            // CR 107.4h — the counts do not say which mana would be snow.
            return total >= _cost.CheapestTotal && (_cost.Snow > 0 || reach.CanPay(_cost));
        }
    }
}
