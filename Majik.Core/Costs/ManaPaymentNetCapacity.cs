using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.ValueObjects;

namespace Majik.Core.Costs;

public sealed partial class ManaPaymentResolver
{
    // CR 601.2g, 605.3a. A filter has to spend its price before adding its
    // output. Bound the net gain in the whole pool or in a set of mana types.
    private sealed class NetManaCapacity(NetManaCapacity.Activation[] activations, long sacrificeGain)
    {
        internal readonly record struct Activation(ICard Source, int Gain, bool Taps, string? Line = null);

        internal long Maximum => activations.Sum(activation => (long)activation.Gain) + sacrificeGain;

        internal long Remaining(ManaPaymentState state)
        {
            var total = sacrificeGain;
            foreach (var activation in activations)
            {
                if (state.IsUnavailable(activation.Source) || activation.Taps && state.Tapped.Contains(activation.Source)
                    || activation.Line is { } line && state.UsedThisTurn.Contains((activation.Source, line)))
                    continue;
                total += activation.Gain;
            }
            return total;
        }

        internal static NetManaCapacity? On(SourceGroup[] groups, IReadOnlySet<ICard> departures,
            Func<IManaAbility, int> gain, bool countTapChoices = false)
        {
            var activations = new List<Activation>();
            HashSet<ICard>? tapChoices = null;
            var perSacrifice = 0;
            foreach (var group in groups)
            {
                if (group.Repeated) return null;
                if (!ManaPaymentState.CanUseMoreThanOnce(group.Abilities))
                {
                    var best = group.Abilities.Max(gain);
                    if (best > 0) activations.Add(new(group.Source, best, group.Abilities.All(ability => ability.TapsAsCost)));
                    continue;
                }

                var once = group.Abilities.Where(ability => !ManaPaymentState.MayRepeat(ability))
                    .GroupBy(ability => (ability.TapsAsCost, Line: ability.TapsAsCost ? null
                        : (ManaPaymentState.BaseAbility(ability) as ManaAbility)?.OnceEachTurnLine));
                foreach (var alternatives in once)
                {
                    var best = alternatives.Max(gain);
                    if (best > 0) activations.Add(new(group.Source, best, alternatives.Key.TapsAsCost, alternatives.Key.Line));
                }

                foreach (var ability in group.Abilities.Where(ManaPaymentState.MayRepeat))
                {
                    var net = gain(ability);
                    if (net <= 0) continue;
                    if (ManaPaymentState.SacrificeOf(ability)?.SacrificeCount is > 0)
                    {
                        perSacrifice = Math.Max(perSacrifice, net);
                        continue;
                    }
                    if (countTapChoices && ability.ExtraCost?.Component is ITapChoiceCost { Requirement.HasVariableCount: false }
                        && ManaPaymentState.CardChoiceOf(ability, ability.Controller) is { } choice && net <= choice.Count)
                    {
                        (tapChoices ??= new(ReferenceEqualityComparer.Instance)).UnionWith(choice.Eligible);
                        continue;
                    }
                    return null;
                }
            }
            // A tap spent on a choice cannot also be spent producing mana (CR 601.2g).
            // Reserve at least one unit for each such tap, even when it has no tap ability.
            if (tapChoices is not null)
            {
                tapChoices.ExceptWith(activations.Where(activation => activation.Taps).Select(activation => activation.Source));
                foreach (var card in tapChoices) activations.Add(new(card, 1, Taps: true));
            }
            // All repeatable sacrifice costs share the same finite supply.
            return new([.. activations], (long)departures.Count * perSacrifice);
        }
    }

    private static bool CannotReachNamedMana(SourceGroup[] groups, IReadOnlySet<ICard> departures,
        ManaPool opening, ManaCost cost)
    {
        // Leave alternative spell payments to the regular search. The sum
        // matters even when each individual color looks reachable: a price
        // of {B/R} always spends one of the two colors being counted.
        var ways = cost.HybridResolutions();
        if (ways.Count != 1) return false;
        var needs = NamedPips(ways[0]);
        var types = ManaTypes.Where(type => needs[type] > 0).ToArray();
        if (types.Length == 0) return false;
        var floating = opening.Counts;
        var missing = types.Sum(type => needs[type] - floating[type]);
        return missing > 0 && NetManaCapacity.On(groups, departures, ability => GainInColors(ability, types)) is { } bound
            && bound.Maximum < missing;
    }

    private static (ManaColor Type, int Count, NetManaCapacity Bound)[] RepeatedPipBounds(SourceGroup[] groups,
        IReadOnlySet<ICard> departures, ManaCost cost)
    {
        var ways = cost.HybridResolutions();
        if (ways.Count != 1) return [];
        var needs = NamedPips(ways[0]);
        var bounds = new List<(ManaColor, int, NetManaCapacity)>();
        foreach (var type in ManaTypes)
        {
            if (needs[type] <= 1) continue;
            ManaColor[] only = [type];
            if (NetManaCapacity.On(groups, departures, ability => GainInColors(ability, only), countTapChoices: true) is { } bound)
                bounds.Add((type, needs[type], bound));
        }
        return [.. bounds];
    }

    private static int GainInColors(IManaAbility ability, ManaColor[] types)
    {
        var made = ProjectedManaAbility.UnitsOf(ability).Count(unit => types.Contains(unit.Color));
        if (ability.ExtraCost?.Mana is not { } price
            || ManaSpendContext.ForAbilityCost(ability.Source as ICard).SpendsAsAnyColor)
            return made;
        var consumed = price.ForPaymentBy(ability.Controller).HybridResolutions()
            .Min(way =>
            {
                var required = NamedPips(way);
                return types.Sum(type => required[type]);
            });
        return made - consumed;
    }

    private static ManaCounts NamedPips(ManaCost price) =>
        new(price.White, price.Blue, price.Black, price.Red, price.Green, price.Colorless);
}
