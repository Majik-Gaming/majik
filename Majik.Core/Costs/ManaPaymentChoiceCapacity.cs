using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.ValueObjects;

namespace Majik.Core.Costs;

public sealed partial class ManaPaymentResolver
{
    /// <summary>
    /// CR 601.2g, 605.3a. A repeatable choice can use its opening supply at
    /// most once per set of objects it takes. Count a shared victim for every
    /// outlet and also for its own mana. Both overestimates keep the bound safe.
    /// </summary>
    private sealed class ChoiceCapacity(ManaCost cost, ChoiceCapacity.Source[] sources, ManaCounts needs)
    {
        private readonly int _demand = cost.MaximumManaPayment;
        private readonly int _cheapest = cost.CheapestTotal;
        private readonly bool _checksColors = cost.HybridResolutions().All(way => way.Snow == 0);

        internal sealed record Source(ICard Card, int Net, ManaCounts Types, bool Taps, ObjectPayment.Part? Choice,
            Permanent[]? Granters, int[]? ExtraWeight);

        internal static ChoiceCapacity? On(SourceGroup[] groups, ManaCost cost, OpeningReads? reads)
        {
            if (OutputBoundOff.Value || NoGrouping || groups.Length == 0) return null;
            var payer = groups[0].Abilities[0].Controller;
            if (payer.Game is { } game && (!game.Services.Triggers.ManaBonusesBoundedByProduction
                || game.Services.Replacements.Has<ManaAddition>()
                || DampingSphereCappedManaAbility.AnyDampingSphereOnBattlefield(game.Players)))
                return null;
            var ways = cost.HybridResolutions().ToArray();
            var needs = ways.Length == 1
                ? new ManaCounts(ways[0].White, ways[0].Blue, ways[0].Black, ways[0].Red, ways[0].Green, ways[0].Colorless)
                : ManaCounts.None;
            var weigh = !needs.IsEmpty && groups.Length > 5;
            List<Source> sources = [];
            foreach (var group in groups)
            {
                if (group.Abilities.Any(ability => ManaPaymentState.IsOpaque(ability)
                    || ManaPaymentState.HasOpaqueRead(ability)
                    // An amount that can only fall is at most what it shows now.
                    || ManaPaymentState.HasVariableOutput(ability) && reads?.FixedOutput(ability) != true
                        && reads?.BoundsPostCostOutput(ability) != true))
                    return null;
                var repeatable = group.Abilities.Where(ManaPaymentState.MayRepeat).ToArray();
                // A permanent that can tap and then sacrifice itself supplies
                // both outputs. Keep separate bounds in this case.
                var once = group.Abilities.Except(repeatable).GroupBy(ability => (ability.TapsAsCost,
                    Line: (ManaPaymentState.BaseAbility(ability) as ManaAbility)?.OnceEachTurnLine, ability.CostSacrificesOnlyItsSource));
                foreach (var options in once) sources.Add(Of(group.Source, options, options.Key.TapsAsCost, null));
                foreach (var options in repeatable.GroupBy(ability =>
                    ManaPaymentState.SacrificeOf(ability) ?? (object?)ability.ExtraCost?.Component))
                {
                    if (ManaPaymentState.CardChoiceOf(options.First(), payer) is not { Count: > 0 } choice
                        || choice.Cost is ITapChoiceCost { Requirement.HasVariableCount: true }
                        || choice.GroupSelection?.HasGroupConditions == true)
                        return null;
                    // CR 613. An object that can become a legal choice during the payment counts from the start.
                    if (reads?.Material is { Changing.Count: > 0 } material)
                        choice = choice with { Eligible = [.. choice.Eligible.Union(material.Changing)] };
                    sources.Add(Of(group.Source, options, false, choice));
                }
            }
            return new(cost, [.. sources], weigh ? needs : ManaCounts.None);

            Source Of(ICard source, IEnumerable<IManaAbility> options, bool taps, ObjectPayment.Part? choice)
            {
                var net = 0;
                var types = ManaCounts.None;
                List<Permanent>? granters = [];
                var extraWeight = weigh ? new int[ManaTypes.Length] : null;
                foreach (var ability in options)
                {
                    var gain = Math.Max(0, ProjectedManaAbility.UnitsOf(ability).Count - (ability.ExtraCost?.Mana?.CheapestTotal ?? 0));
                    net = Math.Max(net, gain);
                    var made = ProjectedManaAbility.CountsOf(ability);
                    types = MaxByType(types, made);
                    if (extraWeight is not null)
                    {
                        var typed = 0;
                        foreach (var type in ManaTypes) typed += Math.Min(needs[type], made[type]);
                        for (var i = 0; i < ManaTypes.Length; i++)
                        {
                            var weight = gain + typed - Math.Min(needs[ManaTypes[i]], made[ManaTypes[i]]);
                            extraWeight[i] = Math.Max(extraWeight[i], weight - 2);
                        }
                    }
                    if (ManaPaymentState.BaseAbility(ability) is ManaAbility { ConditionRead.Grant.Granter: { } granter })
                        granters?.Add(granter);
                    else
                        granters = null;
                }
                return new(source, net, types, taps, choice, granters?.Distinct().ToArray(), extraWeight);
            }
        }

        /// <summary>Null when even the optimistic balance cannot pay. Otherwise
        /// at least this many more activations are needed.</summary>
        internal int? LeastActivations(ManaPaymentState state)
        {
            var total = (long)state.Pool.Units.Length;
            var extra = 0L;
            var pool = state.Pool.Counts;
            var reach = pool;
            Span<long> extraWeight = stackalloc long[ManaTypes.Length];
            extraWeight.Clear();
            foreach (var source in sources)
            {
                if (state.IsUnavailable(source.Card) || source.Taps && state.Tapped.Contains(source.Card)
                    || source.Granters is { } grant && grant.All(state.IsUnavailable)) continue;
                var uses = source.Choice is { } choice
                    ? choice.Eligible.Count(card => !state.IsUnavailable(card)
                        && (choice.Cost is not ITapChoiceCost || !state.Tapped.Contains(card))) / choice.Count
                    : 1;
                if (uses == 0) continue;
                total += (long)source.Net * uses;
                extra += (long)Math.Max(0, source.Net - 1) * uses;
                if (source.ExtraWeight is { } weight)
                    for (var i = 0; i < weight.Length; i++) extraWeight[i] += (long)weight[i] * uses;
                foreach (var type in ManaTypes)
                    reach = reach.Plus(type, (int)Math.Min((long)_demand, (long)source.Types[type] * uses));
            }
            if (total < _cheapest || _checksColors && !reach.CanPay(cost)) return null;
            var missing = Math.Max(0, _cheapest - state.Pool.Units.Length);
            var least = (int)Math.Max(0, missing - extra);
            if (needs.IsEmpty) return least;
            // An activation must supply both the net mana missing and the
            // named colors still missing. Add those two requirements, with
            // one color omitted from the second. Each activation supplies
            // at most two points plus its share of the optimistic excess.
            // A double output of the omitted color cannot also fill a
            // different color's deficit.
            var typedMissing = 0;
            foreach (var type in ManaTypes) typedMissing += Math.Max(0, needs[type] - pool[type]);
            for (var i = 0; i < ManaTypes.Length; i++)
            {
                var weighted = (long)missing + typedMissing - Math.Max(0, needs[ManaTypes[i]] - pool[ManaTypes[i]]);
                least = Math.Max(least, (int)((weighted - extraWeight[i] + 1) / 2));
            }
            return least;
        }
    }
}
