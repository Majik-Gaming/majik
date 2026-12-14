using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.ValueObjects;

namespace Majik.Core.Costs;

/// <summary>
/// #5808 — CR 601.2g: mana abilities are activated before the cost is paid, in
/// any order. A plain source (tap only, fixed output, nothing another cost
/// chooses) needs no earlier activation and changes only its own tapped status
/// and the pool, which nothing in the search reads. So every payment can be
/// reordered with the plain activations first: <see cref="FindOrderedPayment"/>
/// decides them here, once, in their fixed order, and searches in order only
/// over the other sources.
/// </summary>
public sealed partial class ManaPaymentResolver
{
    /// <summary>One plain activation, after those before it.</summary>
    private sealed record PlainPick(IManaAbility Step, PlainPick? Before);

    /// <summary>
    /// What a set of plain activations gives the ordered search: the cost's
    /// coloured and {C} symbols still unpaid, the spare mana of each type that
    /// a price or a hybrid symbol names, and how much other spare mana. Two sets
    /// alike in these differ only in the types of spare mana that can pay
    /// nothing but generic (CR 107.4b), so every payment that completes one
    /// completes the other.
    /// <para><see cref="Idle"/> counts, in a manual payment only, the
    /// activations whose mana the cost does not need: the payment is refused
    /// unless a price takes their mana, so they are told apart.</para>
    /// </summary>
    private readonly record struct PlainClass(ManaCounts Unpaid, ManaCounts Named, int Other, int Idle)
    {
        /// <summary>This with <paramref name="made"/> added: a unit pays the
        /// unpaid symbol of its type first (CR 106.1c, 107.4c). Spare mana past
        /// <paramref name="most"/> can never be spent and is not counted.</summary>
        public PlainClass After(ManaCounts made, bool[] named, int most, bool idle)
        {
            var (unpaid, spareNamed, other) = (Unpaid, Named, Other);
            for (var i = 0; i < ManaTypes.Length; i++)
            {
                var type = ManaTypes[i];
                var count = made[type];
                if (count == 0) continue;
                var pip = Math.Min(count, unpaid[type]);
                unpaid = unpaid.Without(type, pip);
                if (named[i]) spareNamed = spareNamed.Plus(type, Math.Min(count - pip, most - spareNamed[type]));
                else other = Math.Min(most, other + count - pip);
            }
            return new(unpaid, spareNamed, other, Idle + (idle ? 1 : 0));
        }

        /// <summary>Whether this pays everything <paramref name="other"/> does.</summary>
        public bool Covers(PlainClass other)
        {
            if (Other < other.Other || Idle > other.Idle) return false;
            foreach (var type in ManaTypes)
            {
                if (Unpaid[type] > other.Unpaid[type] || Named[type] < other.Named[type]) return false;
            }
            return true;
        }

        public int Strength => Named.Total + Other - Unpaid.Total - Idle;
    }

    private readonly record struct PlainState(PlainClass Class, int Used, PlainPick? Picks);

    /// <summary>Whether every ability of a source is a plain one: it taps and
    /// costs nothing else, makes the same mana whenever it is activated, and
    /// makes mana anything may be paid with. A snow unit is not plain while an
    /// {S} symbol is to be paid (CR 107.4h).</summary>
    private static bool IsPlain(IReadOnlyList<IManaAbility> abilities, bool snowMatters) =>
        abilities.All(ability => ability.TapsAsCost && IsFree(ability)
            && ManaPaymentState.ReasonFor(ability) == OrderedReason.None
            && !ManaPaymentState.HasVariableOutput(ability)
            && !(ManaPaymentState.BaseAbility(ability) is ManaAbility a
                && (a.ConditionRead is not null || a.HasOpaqueCondition || a.HasOpaqueOutput))
            && ability is not ProjectedManaAbility { ActivationPayment: not null }
            && ProjectedManaAbility.UnitsOf(ability).All(unit =>
                unit.Restriction is null && unit.Rider is null && !(snowMatters && unit.Snow)));

    /// <summary>Whether a cost may sacrifice a permanent it does not declare:
    /// neither its own source nor one of a choice's eligible permanents. Every
    /// source then may have another role, so none is plain.</summary>
    private static bool MayRemoveAnyPermanent(IManaAbility ability) =>
        ability.CostSacrificesOrDiscards && !ability.CostSacrificesOnlyItsSource
        && ManaPaymentState.SacrificeOf(ability) is null
        && ability.ExtraCost?.Component is not (IChooseCardToDiscardCost or IChooseCardsCost);

    /// <summary>
    /// The mana types whose spare mana stays counted by type (in the order of
    /// <see cref="ManaTypes"/>): those a mana price or a hybrid or Phyrexian
    /// symbol names, and all of them when a coloured symbol may be paid with
    /// another colour. {S} is not a type (<see cref="IsPlain"/>).
    /// </summary>
    private static bool[] NamedTypes(ManaCost cost, IEnumerable<ManaCost> prices)
    {
        var named = new bool[ManaTypes.Length];
        foreach (var price in prices)
        {
            Name(ManaColor.White, price.White);
            Name(ManaColor.Blue, price.Blue);
            Name(ManaColor.Black, price.Black);
            Name(ManaColor.Red, price.Red);
            Name(ManaColor.Green, price.Green);
            Name(ManaColor.Colorless, price.Colorless);
            Symbols(price);
        }
        Symbols(cost);
        return named;

        void Name(ManaColor type, int count)
        {
            var at = Array.IndexOf(ManaTypes, type);
            if (at >= 0 && count > 0) named[at] = true;
        }

        void Symbols(ManaCost symbols)
        {
            // CR 107.4e — a hybrid symbol's halves: what a resolution asks
            // beyond the plain symbols.
            foreach (var way in symbols.HybridResolutions())
            {
                Name(ManaColor.White, way.White - symbols.White);
                Name(ManaColor.Blue, way.Blue - symbols.Blue);
                Name(ManaColor.Black, way.Black - symbols.Black);
                Name(ManaColor.Red, way.Red - symbols.Red);
                Name(ManaColor.Green, way.Green - symbols.Green);
                Name(ManaColor.Colorless, way.Colorless - symbols.Colorless);
            }
            foreach (var color in symbols.PhyrexianPips) Name(color, 1);
            if (symbols.HasSpendColors) Array.Fill(named, true);
        }
    }

    /// <summary>
    /// The sets of plain activations the ordered search has to try, fewest
    /// sources first: one for each class they can leave (the set with the fewest
    /// sources, the earliest one on a tie), less any class another covers with
    /// no more sources. Empty when a source that must be used has no ability to
    /// use.
    /// </summary>
    private static List<IManaAbility[]> PlainFrontier(
        IReadOnlyList<IReadOnlyList<IManaAbility>> sources, ManaCost cost, bool[] named, int most,
        bool everySource, Func<IManaAbility, bool> usable, Func<IManaAbility, bool> idle)
    {
        var start = new PlainClass(
            new ManaCounts(cost.White, cost.Blue, cost.Black, cost.Red, cost.Green, cost.Colorless), ManaCounts.None, 0, 0);
        var states = new List<PlainState> { new(start, 0, null) };
        foreach (var abilities in sources)
        {
            // A source that need not be used: every state so far stands.
            List<PlainState> next = everySource ? [] : [.. states];
            var index = new Dictionary<PlainClass, int>(next.Count);
            for (var i = 0; i < next.Count; i++) index.Add(next[i].Class, i);
            var options = abilities.Where(usable)
                .Select(ability => (Step: ability, Made: ProjectedManaAbility.CountsOf(ability), Idle: idle(ability))).ToArray();
            foreach (var state in states)
            {
                foreach (var (step, made, unneeded) in options)
                {
                    var reached = state.Class.After(made, named, most, unneeded);
                    if (index.TryGetValue(reached, out var at))
                    {
                        if (state.Used + 1 < next[at].Used) next[at] = new(reached, state.Used + 1, new(step, state.Picks));
                        continue;
                    }
                    index.Add(reached, next.Count);
                    next.Add(new(reached, state.Used + 1, new(step, state.Picks)));
                }
            }
            states = next;
            LastSearchStates += states.Count;
            SearchStatesTotal += states.Count;
            PlainPhaseStatesTotal += states.Count;
        }

        // Fewest sources first, so a class is only compared with those that
        // could cover it: among equal counts the stronger one comes first.
        var kept = new List<(PlainState State, int Found)>();
        foreach (var candidate in states.Select((state, found) => (State: state, Found: found))
                     .OrderBy(c => c.State.Used).ThenByDescending(c => c.State.Class.Strength))
        {
            if (!kept.Exists(k => k.State.Class.Covers(candidate.State.Class))) kept.Add(candidate);
        }
        return kept.OrderBy(k => k.State.Used).ThenBy(k => k.Found).Select(k => Steps(k.State)).ToList();

        static IManaAbility[] Steps(PlainState state)
        {
            var steps = new IManaAbility[state.Used];
            var i = state.Used;
            for (var pick = state.Picks; pick is not null; pick = pick.Before) steps[--i] = pick.Step;
            return steps;
        }
    }

    /// <summary><paramref name="state"/> after <paramref name="steps"/>, or null
    /// when one of them cannot be activated (the life reserved for a Phyrexian
    /// symbol cannot be paid).</summary>
    private static ManaPaymentState? After(ManaPaymentState state, IReadOnlyList<IManaAbility> steps,
        ManaSpendContext? spend, bool keepLastLife, int reservedLife)
    {
        foreach (var step in steps)
        {
            var next = state.Advance(step, spend, keepLastLife: keepLastLife, reservedLife: reservedLife)
                .Select(advanced => advanced.After).FirstOrDefault();
            if (next is null) return null;
            state = next;
        }
        return state;
    }

    private static readonly AsyncLocal<bool> PlainPhaseOff = new();

    /// <summary>Tests only: search every source in order on the current flow
    /// until disposed, to compare the answers.</summary>
    internal static IDisposable WithoutPlainPhase()
    {
        var previous = PlainPhaseOff.Value;
        PlainPhaseOff.Value = true;
        return new Restore(() => PlainPhaseOff.Value = previous);
    }
}
