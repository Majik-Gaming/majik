using System.Collections.Immutable;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;

namespace Majik.Core.Costs;

/// <summary>
/// #5808, #5862, #5903 — CR 601.2g: mana abilities are activated before the cost is
/// paid, in any order. A plain source (tap only, fixed output, nothing another
/// cost chooses) and an order-free one (the same, but costing life, damage to
/// you or energy) need no earlier activation, and change only their own tapped
/// status, the pool and those totals. So a payment can be reordered with them
/// first: <see cref="FindOrderedPayment"/> decides them here, once, in their
/// fixed order, and searches in order only over the other sources. A tap-only
/// ability with an opaque read is decided with them and activated before
/// anything is paid (<see cref="ManaPaymentState.ReadsTheBoardFirst"/>).
/// <para>An order-free source is left to the search in order where the order
/// can matter (<see cref="DecidedFirst"/>).</para>
/// </summary>
public sealed partial class ManaPaymentResolver
{
    /// <summary>The abilities of one source a payment searches: how many times
    /// it must be used, and whether it is named more than once.</summary>
    private readonly record struct SourceGroup(ICard Source, IReadOnlyList<IManaAbility> Abilities, int Required, bool Repeated);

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
        /// unpaid symbol of its type first (CR 107.4b, 107.4c). Spare mana past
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

    /// <summary>A set of plain activations and what it takes from the payer
    /// (#5862): <see cref="Paid"/> is life paid (0 where the life cannot run
    /// out), <see cref="Taken"/> that and the damage dealt, <see cref="Spent"/> the activations that cost more than
    /// a tap.</summary>
    private readonly record struct PlainState(PlainClass Class, int Used, int Paid, int Taken, int Energy, int Spent, PlainPick? Picks)
    {
        /// <summary>Whether this set is no worse than <paramref name="other"/>
        /// in the sources it uses and in what it takes: every payment that
        /// completes <paramref name="other"/> completes it as well, ranked no
        /// lower. Life paid is compared apart from damage, which may take the
        /// last life after it (CR 119.4, 120.3).</summary>
        public bool NoWorseThan(PlainState other) =>
            Used <= other.Used && Paid <= other.Paid && Taken <= other.Taken && Energy <= other.Energy
            && (Used < other.Used || Paid < other.Paid || Taken < other.Taken || Energy < other.Energy || Spent <= other.Spent);
    }

    /// <summary>Whether every ability of a source is a plain one or an
    /// order-free one: it taps once and costs nothing else but life, damage to
    /// you or energy, makes the same mana whenever it is activated (or reads
    /// the board before anything is paid, #5903), and makes mana anything may
    /// be paid with. A snow unit is not plain while an {S} symbol is to be paid
    /// (CR 107.4h). When <paramref name="landsStay"/>, what lands could
    /// produce is the same through the payment (CR 106.7). When
    /// <paramref name="tapGrantsStay"/>, the search has proved that no
    /// activation changes the characteristics granting a tap (CR 613.1f).</summary>
    internal static bool IsPlain(IReadOnlyList<IManaAbility> abilities, bool snowMatters, bool landsStay,
        bool tapGrantsStay = false, OpeningReads? openingReads = null) =>
        abilities.All(ability =>
        {
            var fixedRead = landsStay && ReadsReflected(ability) || tapGrantsStay && ChecksTapGrant(ability)
                || openingReads?.Varies(ability) == false;
            return ability.TapsAsCost
                && (IsFree(ability) && (fixedRead || ManaPaymentState.ReasonFor(ability) == OrderedReason.None)
                    || ManaPaymentState.IsOrderFree(ability) || ManaPaymentState.ReadsTheBoardFirst(ability))
                && (!ManaPaymentState.HasVariableOutput(ability) || openingReads?.FixedOutput(ability) == true)
                // An opaque read must be a tap that can go first.
                && (ManaPaymentState.ReadsTheBoardFirst(ability)
                    || !ManaPaymentState.HasOpaqueRead(ability)
                        && (fixedRead || ManaPaymentState.BaseAbility(ability) is not ManaAbility { ConditionRead.From: not ManaReadFrom.FixedChoice }))
                && ability is not ProjectedManaAbility { ActivationPayment: not null }
                && ProjectedManaAbility.UnitsOf(ability).All(unit =>
                    unit.Restriction is null && unit.Rider is null && !(snowMatters && unit.Snow));
        });

    private static bool ReadsReflected(IManaAbility ability) =>
        ManaPaymentState.BaseAbility(ability) is ManaAbility { ConditionRead.From: ManaReadFrom.CouldProduce, OutputRead: null };

    /// <summary>Whether activating one of <paramref name="abilities"/> may change
    /// what a land could produce: it may take a land, or a permanent that could
    /// give lands something, off the battlefield, or does something nobody
    /// declared. A Treasure sacrificing itself leaves the lands as they are.</summary>
    internal static bool MayChangeTheLands(IEnumerable<IManaAbility> abilities) =>
        abilities.Any(ability => MayRemoveUnspecifiedObject(ability)
            || (ability.CostSacrificesOnlyItsSource || ability.ExtraCost is { SacrificesWhenEmpty: true })
                && !OnlyMakesMana(ability.Source));

    private static bool MayRemoveUnspecifiedObject(IManaAbility ability) =>
        ManaPaymentState.IsOpaque(ability)
        || ability.ExtraCost is { Component: not (null or ITapChoiceCost) }
        || (ability.CostSacrificesOrDiscards && !ability.CostSacrificesOnlyItsSource);

    /// <summary>Known departures whose effects and recipients must be checked (CR 601.2g, 611.3).
    /// Null means an unspecified object could leave, so its order must be kept.</summary>
    private static IReadOnlySet<ICard>? PossibleDepartures(SourceGroup[] groups, IReadOnlyList<HashSet<Permanent>> sacrificeVictims)
    {
        // Opening candidates bound departures only after their eligibility
        // has been proved stable through those departures and other costs.
        HashSet<ICard>? departing = sacrificeVictims.Count == 0 ? null
            : sacrificeVictims.SelectMany(set => set).ToHashSet<ICard>(ReferenceEqualityComparer.Instance);
        foreach (var group in groups)
        {
            var leaves = false;
            foreach (var ability in group.Abilities)
            {
                if (MayRemoveUnspecifiedObject(ability))
                {
                    if (ManaPaymentState.IsOpaque(ability)) return null;
                    if (ManaPaymentState.SacrificeOf(ability) is null)
                    {
                        if (ManaPaymentState.CardChoiceOf(ability, ability.Controller) is not { } choice) return null;
                        (departing ??= new(ReferenceEqualityComparer.Instance)).UnionWith(choice.Eligible);
                    }
                }
                leaves |= group.Source is Permanent { IsPresentOnBattlefield: true } source
                    && (ability.CostSacrificesOnlyItsSource || CanRunOutOfCounters(group, source, ability));
            }
            if (!leaves) continue;
            (departing ??= new(ReferenceEqualityComparer.Instance)).Add(group.Source);
        }
        return departing is null ? ImmutableHashSet<ICard>.Empty : departing;
    }

    private static bool CanRunOutOfCounters(SourceGroup group, Permanent source, IManaAbility ability) =>
        ability.ExtraCost is { SacrificesWhenEmpty: true } price
        && (price.RemovedCounter is not { } counter || source.Counters.Count(counter) <= 1
            || !ability.TapsAsCost || group.Abilities.Any(other => !other.TapsAsCost && other.ExtraCost?.RemovedCounter == counter));

    private static IReadOnlySet<ICard>? CounterSources(IEnumerable<SourceGroup> groups)
    {
        HashSet<ICard>? sources = null;
        foreach (var group in groups)
            if (group.Abilities.Any(ability => ability.ExtraCost is { PlacedCounter: not null } or { RemovedCounter: not null }))
                (sources ??= new(ReferenceEqualityComparer.Instance)).Add(group.Source);
        return sources;
    }

    private static bool OnlyMakesMana(object source) =>
        source is Permanent permanent && !CurrentCharacteristics.HasType(permanent, CardType.Land)
        && permanent.Abilities.All(ability => ability is IManaAbility);

    /// <summary>Whether an activation takes life, damage or energy.</summary>
    private static bool TakesResources(IManaAbility ability) => ability.ExtraCost is { Life: > 0 } or { Energy: > 0 };

    /// <summary>
    /// #5862, #5903 — which of the <paramref name="plain"/> sources are decided
    /// first. One that takes life, damage or energy stays in the search in order
    /// when another source there makes the order matter:
    /// <list type="bullet">
    /// <item>an ability with an opaque read that costs more than its tap, which
    /// may not be activated after a resource is paid
    /// (<see cref="ManaPaymentState.Advance"/>) and may need their mana;</item>
    /// <item>for one that deals damage, an ability there that pays life after
    /// something else (a mana price), which their mana may have to feed before
    /// the life is paid (CR 119.4, 120.3). Not when the life total covers every
    /// source, or the last life or a Phyrexian symbol's life is kept back: then
    /// only the sum matters. A life payment nothing comes before
    /// (<see cref="ManaPaymentState.PaysLifeAhead"/>) is simply made before the
    /// damage.</item>
    /// </list>
    /// </summary>
    private static SourceGroup[] DecidedFirst(SourceGroup[] plain, SourceGroup[] groups, Player payer, bool keepLastLife, int reservedLife)
    {
        var others = groups.Except(plain).SelectMany(group => group.Abilities).ToArray();
        if (others.Any(a => ManaPaymentState.HasOpaqueRead(a) && !ManaPaymentState.ReadsTheBoardFirst(a)))
            return plain.Where(group => !group.Abilities.Any(TakesResources)).ToArray();

        if (keepLastLife || reservedLife > 0 || !others.Any(a =>
                a.ExtraCost is { Life: > 0, DamageToController: 0 } && !ManaPaymentState.PaysLifeAhead(a)))
            return plain;
        var mostTaken = groups.Sum(group => group.Abilities.Max(a => a.ExtraCost?.Life ?? 0));
        var takenAgain = groups.Any(group => ManaPaymentState.CanUseMoreThanOnce(group.Abilities)
            && group.Abilities.Any(a => a.ExtraCost is { Life: > 0 }));
        return Rules.LifePayment.CanPay(payer, mostTaken) && !takenAgain
            ? plain
            : plain.Where(group => !group.Abilities.Any(a => a.ExtraCost is { DamageToController: > 0 })).ToArray();
    }

    /// <summary>Whether a cost may sacrifice a permanent it does not declare:
    /// neither its own source nor one of a choice's eligible permanents. Every
    /// source then may have another role, so none is plain.</summary>
    internal static bool MayRemoveAnyPermanent(IManaAbility ability) =>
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
    /// sources first and then the least life and damage and the least energy:
    /// for each class they can leave, the sets none other of that class is no
    /// worse than (the earliest one on a tie), less any another covers and is no
    /// worse than. A set takes no more than <paramref name="funds"/>. Empty when
    /// a source that must be used has no ability to use.
    /// </summary>
    private static List<IManaAbility[]> PlainFrontier(
        IReadOnlyList<IReadOnlyList<IManaAbility>> sources, ManaCost cost, bool[] named, int most,
        bool everySource, Func<IManaAbility, bool> usable, Func<IManaAbility, bool> idle, ResourceBudget funds,
        DamageBudget? damage, bool searchPaysLife, Func<bool> canContinue, int stateLimit)
    {
        var start = new PlainClass(
            new ManaCounts(cost.White, cost.Blue, cost.Black, cost.Red, cost.Green, cost.Colorless), ManaCounts.None, 0, 0);
        var states = new List<PlainState> { new(start, 0, 0, 0, 0, 0, null) };
        // Life paid is told apart from damage only where it can run out: among
        // these sources, or in the search over the others.
        var paidRunsOut = !funds.CountsDamage && (searchPaysLife || funds.Life < sources.Sum(abilities =>
            abilities.Max(a => ResourcePrice(a, damage, funds.KeepsLastLife).Life)));
        foreach (var abilities in sources)
        {
            var remaining = stateLimit - LastSearchStates;
            if (!everySource && states.Count > remaining)
            {
                CountStates(remaining);
                return [];
            }
            // A source that need not be used: every state so far stands.
            List<PlainState> next = everySource ? [] : [.. states];
            // The states of a class: the latest, and for each the one before it.
            var latest = new Dictionary<PlainClass, int>(next.Count);
            var earlier = new List<int>(next.Count);
            for (var i = 0; i < next.Count; i++)
            {
                earlier.Add(latest.GetValueOrDefault(next[i].Class, None));
                latest[next[i].Class] = i;
            }
            var options = abilities.Where(usable)
                // CR 119.4, 119.8 — life the player cannot pay is no option.
                .Where(a => a.ExtraCost is not { Life: > 0 and var life, DamageToController: 0 }
                    || Rules.LifePayment.CanPay(a.Controller, life))
                .Select(ability => (Step: ability, Made: ProjectedManaAbility.CountsOf(ability), Idle: idle(ability),
                    Price: ResourcePrice(ability, damage, funds.KeepsLastLife),
                    Spent: CostsNothing(ability) ? 0 : 1))
                .ToArray();
            var dropped = false;
            foreach (var state in states)
            {
                if (!canContinue()) return [];
                foreach (var option in options)
                {
                    if (!canContinue()) return [];
                    var paid = state.Paid + option.Price.Life;
                    var taken = state.Taken + option.Price.Life + option.Price.Damage;
                    var energy = state.Energy + option.Price.Energy;
                    if ((funds.CountsDamage ? taken : paid) > funds.Life || energy > funds.Energy) continue;
                    var reached = new PlainState(state.Class.After(option.Made, named, most, option.Idle),
                        state.Used + 1, paidRunsOut ? paid : 0, taken, energy, state.Spent + option.Spent, new(option.Step, state.Picks));
                    var same = latest.GetValueOrDefault(reached.Class, None);
                    var beaten = false;
                    for (var i = same; i != None && !beaten; i = earlier[i])
                        beaten = next[i].Used != Dropped && next[i].NoWorseThan(reached);
                    if (beaten) continue;
                    // It takes the place of the first it is no worse than; the
                    // others are dropped.
                    var place = None;
                    for (var i = same; i != None; i = earlier[i])
                    {
                        if (next[i].Used == Dropped || !reached.NoWorseThan(next[i])) continue;
                        if (place != None)
                        {
                            next[place] = next[place] with { Used = Dropped };
                            dropped = true;
                        }
                        place = i;
                    }
                    if (place != None)
                    {
                        next[place] = reached;
                        continue;
                    }
                    if (next.Count == remaining)
                    {
                        CountStates(remaining);
                        return [];
                    }
                    earlier.Add(same);
                    latest[reached.Class] = next.Count;
                    next.Add(reached);
                }
            }
            if (dropped) next.RemoveAll(state => state.Used == Dropped);
            states = next;
            CountStates(states.Count);
        }

        static void CountStates(int count)
        {
            LastSearchStates += count;
            SearchStatesTotal += count;
            PlainPhaseStatesTotal += count;
        }

        // Fewest sources first, so a class is only compared with those that
        // could cover it: among equal counts and prices the stronger comes first.
        var kept = new List<(PlainState State, int Found)>();
        var strongestKept = int.MinValue;
        foreach (var candidate in states.Select((state, found) => (State: state, Found: found))
                     .OrderBy(c => c.State.Used).ThenBy(c => c.State.Taken).ThenBy(c => c.State.Energy).ThenBy(c => c.State.Spent)
                     .ThenByDescending(c => c.State.Class.Strength).ThenBy(c => c.State.Paid))
        {
            // Covering a different class requires strictly more strength.
            // Equal classes already compared their resource prices above.
            var strength = candidate.State.Class.Strength;
            var covered = false;
            if (strength < strongestKept)
            {
                foreach (var prior in kept)
                {
                    if (!canContinue()) return [];
                    if (!prior.State.NoWorseThan(candidate.State) || !prior.State.Class.Covers(candidate.State.Class)) continue;
                    covered = true;
                    break;
                }
            }
            if (covered) continue;
            kept.Add(candidate);
            strongestKept = Math.Max(strongestKept, strength);
        }
        return kept.OrderBy(k => k.State.Used).ThenBy(k => k.State.Taken).ThenBy(k => k.State.Energy).ThenBy(k => k.State.Spent)
            .ThenBy(k => k.Found).Select(k => Steps(k.State)).ToList();

        static IManaAbility[] Steps(PlainState state)
        {
            var steps = new IManaAbility[state.Used];
            var i = state.Used;
            for (var pick = state.Picks; pick is not null; pick = pick.Before) steps[--i] = pick.Step;
            // CR 119.4, 120.3 — life is paid before damage lowers it.
            return state.Spent == 0 ? steps : steps.OrderBy(PaymentOrder).ToArray();
        }
    }

    /// <summary><see cref="PlainState.Used"/> of a state another replaced.</summary>
    private const int Dropped = -1;

    /// <summary>No state.</summary>
    private const int None = -1;

    /// <summary>#5903 — where a step of a found payment goes among the rest:
    /// an opaque read before anything is paid, then the life payments nothing
    /// comes before, then the others as they were. Neither spends mana made
    /// by an earlier step.</summary>
    private static int Ahead(IManaAbility step) =>
        ManaPaymentState.ReadsTheBoardFirst(step) ? 0 : ManaPaymentState.PaysLifeAhead(step) ? 1 : 2;

    /// <summary><paramref name="state"/> after <paramref name="steps"/>, or null
    /// when one of them cannot be activated (the life reserved for a Phyrexian
    /// symbol cannot be paid).</summary>
    private static ManaPaymentState? After(ManaPaymentState state, IReadOnlyList<IManaAbility> steps,
        ManaSpendContext? spend, bool keepLastLife, int reservedLife, OpeningReads? openingReads = null, Action? undecided = null)
    {
        foreach (var step in steps)
        {
            var next = state.Advance(step, spend, keepLastLife: keepLastLife, reservedLife: reservedLife,
                    openingReads: openingReads, undecided: undecided)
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
