using System.Text;
using Majik.Core.Payments;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Mana;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.Costs;

/// <summary>CR 601.2g–h, 605.3a. A search result contains the actual
/// activations, including the units spent to activate each filter.</summary>
public sealed partial class ManaPaymentResolver
{
    internal static List<IManaAbility>? FindPayment(ManaPool opening, IReadOnlyList<IReadOnlyList<IManaAbility>> options,
        ManaCost cost, ManaSpendContext? spend, bool everySource, int required = -1, bool manual = false,
        bool keepLastLife = false, int reservedLife = 0, bool anyWitness = false, int stateLimit = int.MaxValue,
        bool sourcesOnly = false, SearchLimitStatus? limitStatus = null) =>
        FindPayment(opening, options, cost, spend, everySource, out _, required, manual, keepLastLife,
            reservedLife, anyWitness, stateLimit, sourcesOnly, limitStatus);

    internal static List<IManaAbility>? FindPayment(ManaPool opening, IReadOnlyList<IReadOnlyList<IManaAbility>> options,
        ManaCost cost, ManaSpendContext? spend, bool everySource, out OrderedSearchStop stop,
        int required = -1, bool manual = false, bool keepLastLife = false, int reservedLife = 0,
        bool anyWitness = false, int stateLimit = int.MaxValue, bool sourcesOnly = false,
        SearchLimitStatus? limitStatus = null, AvailabilityShare availabilityShare = default, bool namedSources = false)
    {
        stop = default;
        // The suffix table is the compact form of the same search when no order
        // of activation can change a verdict: one-shot sources that are free, or
        // that cost only life, damage or energy (#5798), under that budget.
        if (spend?.ObjectCosts is not null && options.FirstOrDefault(g => g.Count > 0)?[0].Controller is { } owner)
            spend = spend.Value.ReadEligibility(owner);
        if (spend is { ObjectCosts: not null } or { ReservedLife: > 0 } || reservedLife > 0)
        {
            var payer = options.FirstOrDefault(group => group.Count != 0)?[0].Controller;
            if (payer != null && !ManaPaymentState.Start(payer, opening).CanFinish(spend, reservedLife, keepLastLife))
                return null;
        }
        var life = reservedLife + (spend?.ReservedLife ?? 0);
        var countsDamage = keepLastLife || life > 0;
        var interleavesDamage = InterleavesLifeAndTriggeredDamage(options.SelectMany(group => group), countsDamage);
        if (HasRepeatedSources(options) || spend?.HasTapChoices == true)
            return FindOrderedPayment(opening, options, cost, spend, everySource, required, manual, keepLastLife, reservedLife,
                out stop, anyWitness, stateLimit: stateLimit, sourcesOnly: sourcesOnly, limitStatus: limitStatus,
                availabilityShare: availabilityShare, namedSources: namedSources);
        var counts = spend is { } context ? opening.CountsFor(context) : opening.Counts;
        var fixedDamage = interleavesDamage ? FixedTriggeredDamage(options, spend, countsDamage) : null;
        var reads = OpeningReadProof(options);
        if (reads?.HasClosedConditions == true)
        {
            options = options.Select(group => (IReadOnlyList<IManaAbility>)group.Where(ability =>
                reads.Condition(ability) is not false).ToArray()).ToArray();
            if (options.Where((group, index) => everySource || index == required).Any(group => group.Count == 0))
                return null;
        }
        // Opening grants bound the compact search. Before returning a
        // witness, replay the sequence to check the exact grants it uses.
        var ordered = HasOrderDependentCosts(options, spend, reads, deferTapGrantChecks: true);
        var dynamicDamage = interleavesDamage && fixedDamage is null;
        if (dynamicDamage) return SearchOrdered(limitStatus, availabilityShare, namedSources, out stop);
        bool Direct(IManaAbility a) => !manual || cost.HybridResolutions().Any(plain => Helps(plain, counts, ProjectedManaAbility.CountsOf(a)));
        var free = options.Select(group => (IReadOnlyList<IManaAbility>)group.Where(a =>
            a.ExtraCost?.Mana is null && a is not ProjectedManaAbility { ManaGenerated.IsZero: true } && Direct(a)
            && CanPayItsLife(a)
            && (!ordered || a.TapsAsCost && !a.CostSacrificesOnlyItsSource && (!NeedsOrder(a, reads)
                || fixedDamage is not null && ManaPaymentState.IsOrderFree(a))))
            .ToArray()).ToArray();
        var outputs = Outputs(free);
        var (prices, budget) = Resources(free, opening, life, keepLastLife, fixedDamage);
        List<IManaAbility>? best = null;
        int[]? bestPicks = null;
        foreach (var plain in cost.HybridResolutions())
        {
            if (SearchPayment(outputs, counts, plain, everySource, required, prices, budget, limitStatus) is not { } picks) continue;
            var selected = new List<IManaAbility>();
            for (var i = 0; i < picks.Length; i++)
                if (picks[i] >= 0) selected.Add(free[i][picks[i]]);
            var order = best is null ? -1 : (selected.Count, Price(selected)).CompareTo((best.Count, Price(best)));
            if (order < 0 || order == 0 && (
                    cost.HasSpendColors && ChoiceCount(selected) < ChoiceCount(best!)
                    || cost.HasPlanningResolutions && Earlier(picks, bestPicks!)))
            {
                best = selected;
                bestPicks = picks;
            }
            if (anyWitness) break;
        }
        // Equivalent receipt goals keep the planner's source and output order.
        static bool Earlier(int[] candidate, int[] previous)
        {
            for (var i = 0; i < candidate.Length; i++)
            {
                if (candidate[i] == previous[i]) continue;
                return candidate[i] >= 0 && (previous[i] < 0 || candidate[i] < previous[i]);
            }
            return false;
        }

        static int ChoiceCount(IEnumerable<IManaAbility> steps) =>
            steps.OfType<ProjectedManaAbility>().Sum(a => a.Bundle.Choices.Count);

        int LifeLost(IManaAbility ability) => (ability.ExtraCost?.Life ?? 0) + (fixedDamage?.Loss(ability) ?? 0);

        (int Life, int Energy) Price(IEnumerable<IManaAbility> steps) =>
            (steps.Sum(LifeLost), steps.Sum(a => a.ExtraCost?.Energy ?? 0));

        // CR 119.4, 119.8 — an ability whose life the player cannot pay is no option.
        bool CanPayItsLife(IManaAbility a) =>
            a.ExtraCost is not { Life: > 0 and var paid, DamageToController: 0 } || Rules.LifePayment.CanPay(a.Controller, paid);

        // CR 119.4, 120.3 — life is paid before damage lowers it.
        if (best is not null)
        {
            var steps = best.Exists(a => PaymentOrder(a) != 1) ? best.OrderBy(PaymentOrder).ToList() : best;
            var payer = steps.Count > 1 ? steps[0].Controller : null;
            // CR 305.6, 605.3a: the compact table sees the opening land types.
            // Verify the witness when the prefix can affect who has those abilities.
            if (payer is not null && (steps.Exists(ChecksTapGrant)
                    || steps.Exists(a => ManaPaymentState.BaseAbility(a) is ManaAbility { GivenBy: not null })
                        && ManaPaymentState.HasTypeEffects(payer, intrinsicLandManaOnly: true))
                && After(ManaPaymentState.Start(payer, opening), steps, spend, keepLastLife, reservedLife, reads) is null)
                return SearchOrdered(limitStatus, availabilityShare, namedSources, out stop);

            // The compact pass omits paid filters and board reads. A named
            // payment can use those same sources for less life (CR 119.4).
            // Preserve the original choice on a tie.
            if (everySource && !anyWitness && options.Where((group, i) => group.Count != free[i].Count).Any())
            {
                var lost = steps.Sum(LifeLost);
                if (lost > 0 && lost > options.Sum(group => group.Min(LifeLost))
                    && SearchOrdered(limitStatus, availabilityShare, namedSources, out stop) is { } alternative && alternative.Sum(LifeLost) < lost)
                    return alternative;
            }
            return steps;
        }
        if (!ordered && !HasFilters()) return null;
        return SearchOrdered(limitStatus, availabilityShare, namedSources, out stop);

        bool HasFilters() => options.Any(group => group.Any(a => a.ExtraCost?.Mana is not null));

        List<IManaAbility>? SearchOrdered(SearchLimitStatus? status, AvailabilityShare share, bool named, out OrderedSearchStop interrupted)
        {
            interrupted = default;
            if (SeparateUses(options) is { } uses && OpeningBoundsOutput(uses, reads))
            {
                // CR 601.2g. Ignore filter prices and conflicts. Even when
                // replacements change life along the way, gross mana is an
                // upper bound for single-use sources whose output cannot grow.
                if (HasFilters() && !NoGrouping && opening.Units.Length + MostNet(uses) < cost.CheapestTotal) return null;
                var affordable = dynamicDamage ? uses : uses.Select(group =>
                    (IReadOnlyList<IManaAbility>)group.Where(CanPayItsLife).ToArray()).ToArray();
                var optimistic = Outputs(affordable);
                var (spends, funds) = dynamicDamage ? default : Resources(affordable, opening, life, keepLastLife, fixedDamage);
                // A source with two uses need not make both, and its place in the list is no longer its own.
                var split = !ReferenceEquals(uses, options);
                int[]? picks = null;
                foreach (var plain in cost.HybridResolutions())
                {
                    picks = SearchPayment(optimistic, counts, plain, everySource && !split, split ? -1 : required, spends, funds, status);
                    if (picks is not null) break;
                }
                if (picks is null) return null;
                // CR 601.2g, 605.3a. Whether any order pays: tap every source first, then sacrifice. The replay decides.
                if (split && anyWitness && !everySource && required < 0 && !manual)
                {
                    var steps = picks.SelectMany((pick, i) => pick < 0 ? [] : new[] { affordable[i][pick] })
                        .OrderBy(ability => ability.CostSacrificesOnlyItsSource).ToList();
                    if (steps.Count > 0 && After(ManaPaymentState.Start(steps[0].Controller!, opening), steps, spend, keepLastLife, reservedLife, reads) is { } end
                        && (spend is { } pays ? end.Pool.CountsFor(pays) : end.Pool.Counts).CanPay(cost)
                        && end.CanFinish(spend, reservedLife, keepLastLife))
                        return steps;
                }
            }
            return FindOrderedPayment(opening, options, cost, spend, everySource, required, manual, keepLastLife, reservedLife,
                out interrupted, anyWitness, fixedDamage, reads, stateLimit, sourcesOnly, status, share, named);
        }
    }

    /// <summary>CR 601.2g, 605.3a. The sources with each use in a group of its own: an Eldrazi Spawn that was given a
    /// tap ability can be tapped once and then sacrificed once. Null when a source has any other way to be used again.</summary>
    private static IReadOnlyList<IReadOnlyList<IManaAbility>>? SeparateUses(IReadOnlyList<IReadOnlyList<IManaAbility>> options)
    {
        if (!options.Any(ManaPaymentState.CanUseMoreThanOnce)) return options;
        var uses = new List<IReadOnlyList<IManaAbility>>(options.Count + 1);
        foreach (var group in options)
        {
            if (!ManaPaymentState.CanUseMoreThanOnce(group))
            {
                uses.Add(group);
                continue;
            }
            if (group.Any(ability => ManaPaymentState.IsOpaque(ability) || !ability.TapsAsCost && !ability.CostSacrificesOnlyItsSource))
                return null;
            uses.Add(group.Where(ability => !ability.CostSacrificesOnlyItsSource).ToArray());
            uses.Add(group.Where(ability => ability.CostSacrificesOnlyItsSource).ToArray());
        }
        return uses;
    }

    // ManaRead.Battlefield sees the opening cards minus projected departures.
    // This bounds colours and totals unless decreasing production can unlock
    // a different bonus or bypass a replacement (CR 601.2g, 605.3a).
    private static bool OpeningBoundsOutput(IReadOnlyList<IReadOnlyList<IManaAbility>> options, OpeningReads? reads = null)
    {
        Player? battlefieldReader = null;
        foreach (var group in options)
        foreach (var ability in group)
        {
            if (!ManaPaymentState.CanShowMoreLater(ability) || reads?.FixedOutput(ability) == true) continue;
            if (ManaPaymentState.BaseAbility(ability) is not ManaAbility { OutputRead.From: ManaReadFrom.Battlefield }
                && reads?.BoundsPostCostOutput(ability) != true)
                return false;
            battlefieldReader = ability.Controller;
        }
        if (battlefieldReader is null || !options.Any(group => group.Any(a => MayRemoveUnspecifiedObject(a)
            || a.CostSacrificesOnlyItsSource || a.ExtraCost is { SacrificesWhenEmpty: true })))
            return true;

        var game = battlefieldReader.Game;
        return game is null || (game.Services.Triggers.ManaBonusesBoundedByProduction
            && !game.Services.Replacements.Has<ManaAddition>()
            && !DampingSphereCappedManaAbility.AnyDampingSphereOnBattlefield(game.Players));
    }

    private static bool InterleavesLifeAndTriggeredDamage(IEnumerable<IManaAbility> abilities, bool checkLife)
    {
        var damage = false;
        foreach (var ability in abilities)
        {
            damage |= ManaPaymentState.HasTriggeredDamage(ability);
            checkLife |= ability.ExtraCost is { Life: > 0, DamageToController: 0 };
            if (damage && checkLife) return true;
        }
        return false;
    }

    // CR 605.4a, 702.16e. Only charge hits that reach the player.
    // The price of a filter still has to be paid in activation order.
    internal sealed record DamageBudget(HashSet<Card> Prevented, int LastHit)
    {
        internal int Loss(IManaAbility ability) => ability is ProjectedManaAbility projected
            ? projected.Bundle.DamageSources?.Sum(hit => Prevented.Contains(hit.Source) ? 0 : hit.Amount) ?? 0 : 0;
    }

    private static DamageBudget? FixedTriggeredDamage(IReadOnlyList<IReadOnlyList<IManaAbility>> options,
        ManaSpendContext? spend, bool countsDamage)
    {
        var payer = options.First(group => group.Count > 0)[0].Controller;
        if (spend?.ObjectCosts is not null || payer.Replacements?.Has<LifeLossIntent>() == true
            || payer.Game?.Services.Effects.ManaReaderRevision is not null)
            return null;

        var abilities = options.SelectMany(group => group).ToArray();
        // CR 605.4a. Only the damage is priced here. Variable producers,
        // counter costs and sacrifice choices still advance in order. Account
        // for every possible victim before treating other taps as independent.
        var departures = new HashSet<ICard>(ReferenceEqualityComparer.Instance);
        var counters = new HashSet<ICard>(ReferenceEqualityComparer.Instance);
        foreach (var ability in abilities)
        {
            if (ManaPaymentState.IsOpaque(ability) || ManaPaymentState.HasOpaqueRead(ability)) return null;
            if (ManaPaymentState.SacrificeOf(ability) is { } sacrifice)
                departures.UnionWith(sacrifice.EligiblePermanents(payer));
            else if (ability.ExtraCost?.Component is not null || ability.CostSacrificesOrDiscards || !ability.TapsAsCost)
                return null;
            if (ability.CostSacrificesOnlyItsSource || ability.ExtraCost is { SacrificesWhenEmpty: true })
                departures.Add((ICard)ability.Source);
            if (ability.ExtraCost is { PlacedCounter: not null } or { RemovedCounter: not null })
                counters.Add((ICard)ability.Source);
        }

        var damageSources = abilities.OfType<ProjectedManaAbility>().SelectMany(ability => ability.Bundle.DamageSources ?? [])
            .Select(hit => hit.Source).Distinct().ToArray();
        var changes = PaymentCharacteristicStability.TapChanges | PaymentReadInputs.Life;
        if (counters.Count > 0) changes |= PaymentReadInputs.Counters;
        if (damageSources.Any(departures.Contains)
            || (departures.Count > 0 || counters.Count > 0)
                && (ManaPaymentState.TypePaymentOrder(payer, departures, counters, abilities) != TapOrder.Free
                    || payer.Game?.Services.Effects.ManaTriggerRegistrationMayChange(payer, departures, changes) == true))
            return null;
        if (!damageSources.All(source => DamageSourceInfo.Of(source) is { Lifelink: false, PoisonToPlayers: false }))
            return null;

        if (payer.Replacements is { } replacements && replacements.Has<DamageIntent>())
        {
            // CR 613, 614.1. An opening Applies result can change after a tap.
            // Exclude only hits outside an effect's scope for the entire payment.
            foreach (var scope in replacements.DamageScopes())
            {
                if (scope.RequiresCreatureRecipient || scope.RequiresPermanentRecipient) continue;
                if (scope.RequiresControllerOf?.Controller is { } controller
                    && !ReferenceEquals(controller, payer) && !MayChangeThrough(Layer.Control)) continue;
                if (scope.RequiresCreatureSource && !MayChangeThrough(Layer.Abilities)
                    && !damageSources.Any(IsCreatureDamageSource)
                    && !abilities.Any(a => a.ExtraCost is { DamageToController: > 0 } && IsCreatureDamageSource(a.Source)))
                    continue;
                return null;
            }
        }

        var prevented = damageSources.Where(source => ProtectionDamagePrevention.Instance.Applies(
            DamageFunnel.IntentFor(payer, 1, source, combat: false)!, [])).ToHashSet();
        // CR 615.12. A suppressor can depend on the current prefix, but
        // without a relevant prevention effect it cannot change these hits.
        if (prevented.Count > 0 && (payer.Replacements?.Suppressors.Count > 0 || departures.Count > 0
            || counters.Count > 0 || ManaPaymentState.HasTypeEffects(payer, knownDepartures: departures))) return null;
        var budget = new DamageBudget(prevented, 0);
        if (countsDamage) return budget;

        // CR 119.4. With no life reserved, pay life first. The trigger of
        // the last such tap follows its payment. For equal hits this gives
        // exactly one hit of slack, regardless of which subset is selected.
        int? hit = null;
        foreach (var ability in abilities)
        {
            if (ability.ExtraCost is not { Life: > 0, DamageToController: 0 }) continue;
            if (!ManaPaymentState.PaysLifeAhead(ability)) return null;
            var loss = budget.Loss(ability);
            if (hit is not null && hit != loss) return null;
            hit = loss;
        }
        return budget with { LastHit = hit ?? 0 };

        bool MayChangeThrough(Layer layer) => payer.Game?.Services.Effects.RegisteredEffects.Any(effect =>
            effect.ChangesCharacteristics && effect.Layer <= layer) == true;

        bool IsCreatureDamageSource(object source) => DamageFunnel.IntentFor(payer, 1, source, combat: false)!.SourceIsCreature;
    }

    private static int PaymentOrder(IManaAbility ability) => ability.ExtraCost switch
    {
        // #5903 — an opaque read is activated before anything is paid.
        null when ManaPaymentState.ReadsTheBoardFirst(ability) => -1,
        { DamageToController: > 0 } => 3,
        { Life: > 0 } => 0,
        { Energy: > 0 } => 2,
        _ => 1,
    };

    /// <summary>
    /// What each of <paramref name="options"/> costs in life, damage and energy,
    /// and what the payer can fund: the life rule as the ordered search applies
    /// it (<see cref="ManaPaymentState.Advance"/> and
    /// <see cref="ManaPaymentState.CanFinish"/>). Null when none costs any.
    /// <para>Life paid is at most the life total (CR 119.4). With the last life
    /// kept, or life reserved for a Phyrexian symbol paid after the abilities
    /// (CR 601.2h), damage counts against what is left too.</para>
    /// </summary>
    private static (ResourceCost[][]? Costs, ResourceBudget Budget) Resources(
        IReadOnlyList<IReadOnlyList<IManaAbility>> options, ManaPool opening, int reservedLife, bool keepLastLife,
        DamageBudget? damage = null)
    {
        if (damage is null && !options.Any(group => group.Any(a => a.ExtraCost is { Life: > 0 } or { Energy: > 0 }
                || keepLastLife && ManaAbilityCosts.TapDamage(a) > 0)))
            return (null, default);
        var costs = options.Select(group => group.Select(a => ResourcePrice(a, damage, keepLastLife)).ToArray()).ToArray();
        if (options.All(group => group.Count == 0)) return (null, default);
        var countsDamage = keepLastLife || reservedLife > 0;
        var most = costs.Sum(group => group.Length == 0 ? 0 : group.Max(c => c.Life + (countsDamage ? c.Damage : 0)));
        var payer = options.First(group => group.Count != 0)[0].Controller;
        var start = ManaPaymentState.Start(payer, opening);
        var room = 0;
        while (room < most && (countsDamage
                   ? start.HasLife(room + 1 + reservedLife, keepLastLife)
                   : start.CanPayLife(room + 1, keepLastLife: false)))
            room++;
        return (costs, new ResourceBudget(room + (damage?.LastHit ?? 0), start.Energy, countsDamage, keepLastLife));
    }

    // The damage of a trigger that waits (ManaAbilityCosts.TapDamage) counts only against a last life that is kept.
    private static ResourceCost ResourcePrice(IManaAbility ability, DamageBudget? damage, bool keepsLastLife)
    {
        var price = ability.ExtraCost;
        var life = price is { DamageToController: 0 } ? price.Life : 0;
        var hit = damage?.Loss(ability) ?? 0;
        var prefix = life > 0 ? damage?.LastHit ?? 0 : 0;
        var waiting = keepsLastLife ? ManaAbilityCosts.TapDamage(ability) : 0;
        return new(life + prefix, (price?.DamageToController ?? 0) + hit + waiting - prefix, price?.Energy ?? 0);
    }

    internal static bool NeedsOrderedSearch(IReadOnlyList<IReadOnlyList<IManaAbility>> options, ManaSpendContext? spend = null) =>
        spend?.HasTapChoices == true || HasSharedResources(options, spend) || HasRepeatedSources(options);

    private static bool HasSharedResources(IReadOnlyList<IReadOnlyList<IManaAbility>> options, ManaSpendContext? spend) =>
        options.Any(group => group.Any(ManaPaymentState.NeedsTracking) || ManaPaymentState.CanUseMoreThanOnce(group))
        || (spend is { ObjectCosts: not null } && options.Any(group => group.Any(a => a.CostSacrificesOnlyItsSource)));

    /// <summary><see cref="HasSharedResources"/> without the abilities whose
    /// order does not matter (<see cref="ManaPaymentState.IsOrderFree"/>,
    /// #5798): when false, the compact search's answer is the answer.
    /// <see cref="HasSharedResources"/> still counts them: the manual list and
    /// the rider preference treat a source with a cost as costed.</summary>
    private static bool HasOrderDependentCosts(IReadOnlyList<IReadOnlyList<IManaAbility>> options, ManaSpendContext? spend,
        OpeningReads? reads = null, bool deferTapGrantChecks = false) =>
        options.Any(group => group.Any(a => NeedsOrder(a, reads) && !ManaPaymentState.IsOrderFree(a)
                && (!deferTapGrantChecks || !ChecksTapGrant(a)))
            || ManaPaymentState.CanUseMoreThanOnce(group))
        || (spend is { ObjectCosts: not null } && options.Any(group => group.Any(a => a.CostSacrificesOnlyItsSource)));

    private static bool NeedsOrder(IManaAbility ability, OpeningReads? reads) =>
        ManaPaymentState.ReasonFor(ability) switch
        {
            OrderedReason.None => false,
            OrderedReason.ReadsPaymentState when reads?.Varies(ability) == false =>
                ability.ExtraCost is not null || ManaPaymentState.HasTriggeredDamage(ability)
                || ManaPaymentState.IsOpaque(ability) || ManaPaymentState.MayRepeat(ability)
                || ability.CostSacrificesOrDiscards && !ability.CostSacrificesOnlyItsSource,
            _ => true,
        };

    private static bool ChecksTapGrant(IManaAbility ability) => ability.TapsAsCost && IsFree(ability)
        && ManaPaymentState.BaseAbility(ability) is ManaAbility { ConditionRead.From: ManaReadFrom.GrantedTap, OutputRead: null };

    /// <summary>Whether <see cref="FindPayment"/> never enters the ordered
    /// search for any part of <paramref name="options"/>: no filter, no tap
    /// choice, no source used twice and no order-dependent cost.</summary>
    private static bool EveryTierIsCompact(IReadOnlyList<IReadOnlyList<IManaAbility>> options, ManaSpendContext? spend) =>
        spend?.HasTapChoices != true && !HasRepeatedSources(options) && !HasOrderDependentCosts(options, spend)
        && !options.Any(group => group.Any(a => a.ExtraCost?.Mana is not null));

    private static bool HasRepeatedSources(IReadOnlyList<IReadOnlyList<IManaAbility>> options)
    {
        var sources = new HashSet<object>(ReferenceEqualityComparer.Instance);
        return options.Any(group => group.Count != 0 && !sources.Add(group[0].Source));
    }

    private const int OrderedStateLimit = 20_000;
    private const int OrderedWorkLimit = 500_000;
    private const int OrderedDepthLimit = 256;
    private static readonly AsyncLocal<int?> StateCap = new();

    /// <summary>Whether a search stopped at its limit before it found any payment:
    /// "no payment" is then no answer.</summary>
    internal sealed class SearchLimitStatus(PromptSearchBudget? prompt = null)
    {
        internal PromptSearchBudget? Prompt { get; } = prompt;
        internal bool Reached { get; set; }
    }

    // CR 601.2g. Discovery questions share the allowance for one payment prompt.
    // The allowance covers several split and source probes on small boards.
    internal sealed class PromptSearchBudget(int states = 6_000)
    {
        private readonly int _allowance = states;
        internal int Remaining { get; private set; } = states;
        internal OrderedSearchStop Stop { get; private set; }

        internal bool PreferenceWasLimited { get; set; }

        internal int Used => _allowance - Remaining;

        internal void Spend(int count) => Remaining -= count;

        // A share for a question whose stop leaves the prompt's answer open; its use is spent here.
        internal PromptSearchBudget Part(int most) => new(Math.Min(most, Remaining));

        internal void Record(OrderedSearchStop stop)
        {
            if (!Stop.Reached) Stop = stop;
        }

        internal void Report(Player payer, ManaCost cost, bool hasWitness)
        {
            if (Stop.Reached) ReportOrderedLimit(payer, cost, Stop with { States = Used }, hasWitness);
        }
    }

    /// <summary>Tests only: stop each search in order at
    /// <paramref name="states"/> on the current flow until disposed, so a bound
    /// that fails does not run without end.</summary>
    internal static IDisposable WithStateCap(int states)
    {
        var previous = StateCap.Value;
        StateCap.Value = states;
        return new Restore(() => StateCap.Value = previous);
    }

    // Extra states go to the later splits when a tiny budget cannot fund them all.
    internal readonly record struct AvailabilityShare(int Index, int Count)
    {
        internal bool IsAvailability => Count > 0;

        internal int Of(int budget) => Count <= 1 || budget == int.MaxValue ? budget
            : budget / Count + (Index >= Count - budget % Count ? 1 : 0);
    }

    internal readonly record struct OrderedSearchStop(string? Reason, int States, int Work)
    {
        internal bool Reached => Reason is not null;
    }

    internal static List<IManaAbility>? FindOrderedPayment(ManaPool opening,
        IReadOnlyList<IReadOnlyList<IManaAbility>> options, ManaCost cost, ManaSpendContext? spend,
        bool everySource, int required, bool manual, bool keepLastLife, int reservedLife, bool anyWitness = false,
        DamageBudget? fixedDamage = null, OpeningReads? openingReads = null, int stateLimit = int.MaxValue,
        bool sourcesOnly = false, SearchLimitStatus? limitStatus = null) =>
        FindOrderedPayment(opening, options, cost, spend, everySource, required, manual, keepLastLife, reservedLife,
            out _, anyWitness, fixedDamage, openingReads, stateLimit, sourcesOnly, limitStatus);

    private static List<IManaAbility>? FindOrderedPayment(ManaPool opening,
        IReadOnlyList<IReadOnlyList<IManaAbility>> options, ManaCost cost, ManaSpendContext? spend,
        bool everySource, int required, bool manual, bool keepLastLife, int reservedLife, out OrderedSearchStop stop,
        bool anyWitness = false, DamageBudget? fixedDamage = null, OpeningReads? openingReads = null,
        int stateLimit = int.MaxValue, bool sourcesOnly = false, SearchLimitStatus? limitStatus = null,
        AvailabilityShare availabilityShare = default, bool namedSources = false)
    {
        stop = default;
        LastSearchStates = 0;
        var orderedStates = 0;
        var work = 0;
        string? exhausted = null;
        var undecided = false;
        void LeaveUndecided() => undecided = true;
        Action leaveUndecided = LeaveUndecided;
        // A list of named sources has its own bounded question, independent of discovery.
        if (!namedSources) stateLimit = Math.Min(stateLimit, StateCap.Value ?? int.MaxValue);
        if (options.Where((group, index) => everySource || index == required).Any(group => group.Count == 0))
            return null;
        openingReads ??= OpeningReadProof(options);
        var groups = options.Select((group, index) => (group, index)).Where(item => item.group.Count != 0)
            .GroupBy(item => (ICard)item.group[0].Source)
            .Select(bySource => new SourceGroup(bySource.Key, openingReads?.HasClosedConditions == true
                    ? bySource.First().group.Where(ability => openingReads.Condition(ability) is not false).ToArray()
                    : bySource.First().group,
                Required: everySource ? bySource.Count() : bySource.Any(g => g.index == required) ? 1 : 0,
                Repeated: bySource.Skip(1).Any())).ToArray();
        if (groups.Any(group => group.Required > 0 && group.Abilities.Count == 0)) return null;
        if (groups.Any(group => group.Abilities.Count == 0))
            groups = groups.Where(group => group.Abilities.Count != 0).ToArray();
        if (groups.Length == 0)
            return Count(opening).CanPay(cost) ? [] : null;

        // A yes/no question takes any payment. A source that is sacrificed gives up its other outputs, so try its
        // larger one first (a Treasure's granted two mana before its printed one): fewer activations reach a payment.
        if (anyWitness && !manual)
            groups = [.. groups.Select(group => group.Abilities.Count < 2
                    || !group.Abilities.All(ability => ability.CostSacrificesOnlyItsSource) ? group
                : group with { Abilities = [.. group.Abilities.OrderByDescending(ability => ProjectedManaAbility.CountsOf(ability).Total)] })];

        var payer = groups[0].Abilities[0].Controller;
        var discoveryLimit = namedSources ? int.MaxValue : payer.Game?.Options.OrderedManaSearchStateLimit ?? int.MaxValue;
        var orderedLimit = Math.Min(discoveryLimit,
            NoGrouping ? int.MaxValue : OrderedStateLimit);
        orderedLimit = availabilityShare.Of(orderedLimit);
        var workLimit = availabilityShare.Of(OrderedWorkLimit);
        stateLimit = availabilityShare.Of(stateLimit);
        var prompt = limitStatus?.Prompt;
        if (prompt is not null) stateLimit = Math.Min(stateLimit, availabilityShare.Of(prompt.Remaining));
        var initial = ManaPaymentState.Start(payer, opening);
        var path = new List<IManaAbility>();
        List<IManaAbility>? best = null;
        (int Total, int Life, int Energy, int Spending) bestRank = default;
        var failed = new Dictionary<string, int>();
        var active = new HashSet<string>();
        var witnessOnly = manual && required >= 0;
        // A yes/no question (an offer's affordability check) or the prompt's
        // list needs one witness, of any size or price: the first found ends it.
        var firstWitness = witnessOnly || anyWitness;
        var depthLimit = int.MaxValue;
        var ordinals = new Dictionary<object, int>();
        var restrictions = new Dictionary<SpendRestriction, int>();
        // A search writes one key for each position it reaches, so they share these.
        var keyText = new StringBuilder();
        var keyIds = new List<int>();
        var keyUnits = new List<(int Kind, int Restriction, bool Snow)>();
        var filters = groups.SelectMany(g => g.Abilities).Where(a => a.ExtraCost?.Mana is { IsZero: false }).ToArray();
        var filterSpends = filters.Select(a => ManaSpendContext.ForAbilityCost(a.Source as ICard)).Distinct().ToArray();
        var priceLimit = filters.Select(a => a.ExtraCost!.Mana!.MaximumManaPayment).DefaultIfEmpty(0).Max();
        // One useful set of mana per required symbol, with enough reserve for
        // the largest filter and the one-shot filters that could feed it.
        var reserve = cost.MaximumManaPayment + priceLimit * (groups.Length + 1);

        // Identical tokens may be interchangeable as sacrifices for the same
        // eligibility tests. Keep mana producers distinct for future activations.
        var producers = groups.Select(group => group.Source).ToHashSet();
        var sacrificeCosts = groups.SelectMany(g => g.Abilities)
            .Select(ManaPaymentState.SacrificeOf).OfType<ISacrificeChoiceCost>().Distinct().ToArray();
        var sacrificeVictims = sacrificeCosts.Select(c => c.EligiblePermanents(payer).ToHashSet()).ToArray();
        var sacrificeEligible = sacrificeVictims.Concat((spend?.ObjectCosts ?? []).Select(e => e.Cost)
            .OfType<ISacrificeChoiceCost>().Select(c => c.EligiblePermanents(payer).ToHashSet())).ToArray();
        var groupSensitive = sacrificeCosts.Cast<object>().Concat((spend?.ObjectCosts ?? []).Select(e => e.Cost))
            .OfType<IObjectSelectionCost>().Any(c => c.Selection.HasGroupConditions);
        var nominated = spend?.ObjectNominations?.Values.SelectMany(choice => choice.Objects).ToHashSet();
        var tapCosts = groups.SelectMany(g => g.Abilities).Select(a => a.ExtraCost?.Component)
            .Concat((spend?.ObjectCosts ?? []).Select(e => e.Cost as ICost)).OfType<ITapChoiceCost>().Distinct().ToArray();
        var tapEligible = tapCosts.Select(c => c.EligibleToTap(payer).ToHashSet()).ToArray();
        var landsStay = !MayChangeTheLands(groups.SelectMany(g => g.Abilities));
        var boardReaders = groups.SelectMany(group => group.Abilities).Where(a =>
            ManaPaymentState.BaseAbility(a) is ManaAbility { ReadsPaymentState: true }
            && !(landsStay && ReadsReflected(a))).ToArray();
        var materialVaries = openingReads?.MaterialChoicesVary == true || NoGrouping
            && groups.Any(group => group.Abilities.Any(CanChangeMaterialChoices));
        var readsBoard = materialVaries || boardReaders.Any(a => openingReads?.Varies(a) != false);
        var departures = readsBoard && !materialVaries ? PossibleDepartures(groups, sacrificeVictims) : null;
        var typeEffects = readsBoard && ManaPaymentState.HasTypeEffects(payer, knownDepartures: departures);
        var basicLandTypeEffects = typeEffects
            && ManaPaymentState.HasTypeEffects(payer, intrinsicLandManaOnly: true, knownDepartures: departures);
        var readsSourceCounters = readsBoard && groups.Any(g => g.Abilities.Any(ability =>
            ManaPaymentState.BaseAbility(ability) is ManaAbility { ConditionRead.From: ManaReadFrom.SourceCounters }
                or ManaAbility { OutputRead.From: ManaReadFrom.SourceCounters }));
        var equivalent = new Dictionary<ICard, object>();

        // #5808, #5862, CR 601.2g — plain and order-free sources are decided
        // first, once (PlainFrontier); the search in order is over the rest only.
        var snowMatters = cost.Snow > 0 || filters.Any(a => a.ExtraCost!.Mana!.Snow > 0);
        var otherCosts = (spend?.ObjectCosts ?? []).SelectMany(e => (e.Part ?? e.Read(payer).Part)?.Eligible ?? [])
            .Concat(nominated ?? []).Concat(spend?.Tapped ?? []).Concat(spend?.Taken ?? []).Concat(spend?.Attacking ?? []);
        var chosenFromElsewhere = sacrificeEligible.Concat(tapEligible).SelectMany(set => set)
            .Concat(otherCosts).ToHashSet(ReferenceEqualityComparer.Instance);
        var hasChoices = sacrificeCosts.Length != 0 || tapCosts.Length != 0;
        var hasSourceOnlyCosts = false;
        foreach (var group in groups)
            for (var i = 0; i < group.Abilities.Count; i++)
            {
                var ability = group.Abilities[i];
                if (ability.ExtraCost is not { } price) continue;
                hasSourceOnlyCosts |= price.SpendsOnlyItsSource;
                if (price.Component is not (IChooseCardToDiscardCost or IChooseCardsCost or IObjectSelectionCost)
                    || price.Component is ITapChoiceCost || ManaPaymentState.SacrificeOf(ability) is not null)
                    continue;
                if (ManaPaymentState.CardChoiceOf(ability, payer) is not { } choice) continue;
                chosenFromElsewhere.UnionWith(choice.Eligible);
                hasChoices = true;
            }
        var unknownVictims = groups.Any(g => g.Abilities.Any(MayRemoveAnyPermanent));
        // CR 601.2g, 613. Only the permanents an effect can change during this payment need every order.
        var material = materialVaries && !unknownVictims ? openingReads?.Material : null;
        if (material is not null) chosenFromElsewhere.UnionWith(material.Changing);
        var fixedProduction = !NoGrouping && !OutputBoundOff.Value && filters.Length > 0 && !materialVaries
            && !unknownVictims && payer.Game is { } fixedGame && !fixedGame.Services.Triggers.HasManaAdded
            && !fixedGame.Services.Replacements.Has<ManaAddition>()
            && !DampingSphereCappedManaAbility.AnyDampingSphereOnBattlefield(fixedGame.Players)
            && groups.All(group => group.Abilities.All(ability =>
                !ManaPaymentState.IsOpaque(ability) && !ManaPaymentState.HasOpaqueRead(ability)
                && (!ManaPaymentState.HasVariableOutput(ability) || openingReads?.FixedOutput(ability) == true)));
        var netDepartures = fixedProduction ? departures ?? PossibleDepartures(groups, sacrificeVictims) : null;
        if (netDepartures is not null && !PaymentCharacteristicStability.IsFixed(payer, CharacteristicSet.None,
                PaymentReadInputs.All, departures: netDepartures, manaTriggers: true, localManaGrantsMayChange: true))
            netDepartures = null;
        if (netDepartures is not null && spend?.SpendsAsAnyColor != true
            && CannotReachNamedMana(groups, netDepartures, opening, cost))
            return null;
        var lifeKeptBack = reservedLife + (spend?.ReservedLife ?? 0);
        var preserveCostOrder = false;
        // A trigger may force ordered payment without distinguishing the
        // remaining taps. GroupAlike still checks costs and projected units.
        TapOrder RequiredOrder()
        {
            if (materialVaries) return TapOrder.Distinct;
            if (!readsBoard) return TapOrder.Free;
            const PaymentReadInputs tapChanges = PaymentCharacteristicStability.TapChanges;
            var checkTypes = false;
            var laterReads = CharacteristicSet.None;
            var payerPowerOnly = true;
            var checksExactGrant = false;
            var checksPostCostOutput = false;
            var activations = groups.SelectMany(g => g.Abilities);
            foreach (var ability in activations)
            {
                if (openingReads?.Varies(ability) == false || ManaPaymentState.BaseAbility(ability) is not ManaAbility mana)
                    continue;
                if (mana.PostCostOutput is { } output && openingReads?.FixedOutput(ability) != true)
                {
                    if (!output.HasFixedInputs) return TapOrder.Distinct;
                    laterReads |= output.Characteristics;
                    checksPostCostOutput = true;
                    if ((output.Characteristics & PaymentCharacteristicStability.PowerAndToughness) != 0)
                        payerPowerOnly &= output is PostCostManaOutput { ChecksMinimumCreaturePower: true };
                }
                if (mana.ConditionRead is not { Through: { } last } condition) continue;
                var grant = condition.From == ManaReadFrom.GrantedTap;
                // Counter changes can end a grant but never occur in the pure tap phase.
                var inputsToCheck = grant ? tapChanges : PaymentReadInputs.All;
                if ((condition.Inputs & inputsToCheck) != 0) return TapOrder.Distinct;
                if (last > Sublayer.Type)
                {
                    laterReads |= condition.Characteristics;
                    checksExactGrant |= grant;
                    if ((condition.Characteristics & PaymentCharacteristicStability.PowerAndToughness) != 0)
                        payerPowerOnly &= ManaPaymentState.CreaturePowerCondition(ability) is not null;
                }
                checkTypes |= condition.BasicLandTypesOnly ? basicLandTypeEffects : typeEffects;
            }
            var checksLaterLayers = laterReads != CharacteristicSet.None;
            if (!checkTypes && !checksLaterLayers) return TapOrder.Free;
            if (departures is null) return TapOrder.Distinct;
            if (checksLaterLayers && !PaymentCharacteristicStability.IsFixed(payer, laterReads, tapChanges,
                exactAbilities: checksExactGrant || checksPostCostOutput,
                haste: checksPostCostOutput || groups.Any(g => g.Source is Permanent { HasSummoningSickness: true } source
                    && source.IsEffectivelyCreature() && g.Abilities.Any(a => a.TapsAsCost)), payerPowerOnly: payerPowerOnly))
                return TapOrder.Distinct;
            // CR 605.3a, 613. Pure taps can move together even when a later
            // cost changes power or a grant. Keep those costs in the search.
            preserveCostOrder = checksLaterLayers
                && (departures.Count > 0 || activations.Any(a => !OnlyTapsAndPaysMana(a)));
            return ManaPaymentState.TypePaymentOrder(payer, departures, CounterSources(groups), activations, chosenFromElsewhere);
        }

        static bool OnlyTapsAndPaysMana(IManaAbility ability) => ability.TapsAsCost
            && !ManaPaymentState.IsOpaque(ability) && !ManaPaymentState.HasOpaqueRead(ability)
            && !ManaPaymentState.HasTriggeredDamage(ability)
            && !ability.CostSacrificesOrDiscards && !ability.CostSacrificesOnlyItsSource
            && ability.ExtraCost is null or
                { Component: null, PlacedCounter: null, RemovedCounter: null, SacrificesWhenEmpty: false,
                    Opaque: false, Life: 0, DamageToController: 0, Energy: 0 };

        var tapOrder = RequiredOrder();
        var orderedPayment = tapOrder != TapOrder.Free;
        var tapsFirst = material is { TapsKeepChoices: true } && boardReaders.All(a => openingReads!.Varies(a) == false);
        preserveCostOrder |= tapsFirst;
        var orderedDamage = fixedDamage is null
            && InterleavesLifeAndTriggeredDamage(groups.SelectMany(g => g.Abilities), keepLastLife || lifeKeptBack > 0);
        // RequiredOrder proves the grant's characteristic read is fixed before this phase can run.
        var plainGroups = PlainPhaseOff.Value || unknownVictims || orderedPayment && !tapsFirst ? [] : DecidedFirst(
            groups.Where(g => !g.Repeated && (g.Required == 0 || everySource && g.Required == 1)
                && !chosenFromElsewhere.Contains(g.Source)
                && IsPlain(g.Abilities, snowMatters, landsStay, tapGrantsStay: true, openingReads: openingReads)
                && !(orderedDamage && g.Abilities.Any(ManaPaymentState.HasTriggeredDamage))).ToArray(),
            groups, payer, keepLastLife, lifeKeptBack);
        if (preserveCostOrder)
            plainGroups = plainGroups.Where(group => group.Abilities.All(OnlyTapsAndPaysMana)).ToArray();
        var ordered = groups.Where(g => !plainGroups.Any(p => ReferenceEquals(p.Source, g.Source))).ToArray();
        var netCapacity = netDepartures is null ? null : NetManaCapacity.On(ordered, netDepartures, NetGain, countTapChoices: true);
        var repeatedPipBounds = netDepartures is null || spend?.SpendsAsAnyColor == true ? []
            : RepeatedPipBounds(ordered, netDepartures, cost);
        var pending = ordered.ToDictionary(group => group.Source, group => group.Required);
        var exchangeDepartures = !readsBoard && !unknownVictims && tapOrder == TapOrder.Free
            && openingReads?.StableDepartures == true && !manual && !everySource && required < 0;
        var tokens = tapOrder == TapOrder.Distinct || exchangeDepartures || unknownVictims || GroupingOff.Value != Ungrouped.Nothing
            ? null : ExchangeableTokens.On(payer, groups);
        var stableTaps = !readsBoard && !unknownVictims && openingReads?.StableDepartures == true
            && groups.All(group => group.Abilities.All(OnlyTapsAndPaysMana));
        var needsChoiceSearch = hasChoices || hasSourceOnlyCosts && !stableTaps;
        var capacity = needsChoiceSearch && (!materialVaries || material is not null)
            ? ChoiceCapacity.On(groups, cost, openingReads) : null;
        if (capacity is not null && capacity.LeastActivations(initial) is null) return null;
        var byIdentity = false;
        var alike = tapOrder == TapOrder.Distinct ? [] : GroupAlike(ordered, opening, chosenFromElsewhere,
            openingReads, exchangeDepartures, tokens, stableTaps, out byIdentity);
        var choiceGroups = (!materialVaries || material is not null) && !unknownVictims && needsChoiceSearch
            ? GroupChoiceResources(groups, opening, payer, spend, openingReads,
                material?.Inert ?? departures ?? PossibleDepartures(groups, sacrificeVictims),
                otherCosts.ToHashSet(ReferenceEqualityComparer.Instance), groupSensitive, material)
            : null;
        if (choiceGroups is not null)
        {
            var offset = alike.Count == 0 ? 0 : alike.Values.Max() + 1;
            foreach (var (card, kind) in choiceGroups) alike[card] = offset + kind;
        }
        // What each ability shows stands through the search: the board does not
        // change while it looks. Reading it asks the layers, so ask once.
        var covered = sourcesOnly && !manual && !everySource && required < 0
            ? CoveredOutputs(ordered, cost, openingReads) : null;
        var shown = ordered.SelectMany(group => group.Abilities.Select((ability, at) =>
                (group.Source, Ability: ability, Makes: ProjectedManaAbility.CountsOf(ability), At: at)))
            .Where(step => covered?.Contains(step.Ability) != true).ToArray();
        // #6467 — a manual payment is refused when a named source's mana is
        // spent on nothing; while generic mana is unpaid, any mana pays it.
        // CR 106.4, 107.4b. Equal tokens reach each count with every mix of spare
        // colors. Those mixes are one position when nothing can read the pool.
        var readsIgnorePool = byIdentity && tokens!.PoolIsUnread(groups, openingReads);
        var choiceReadsIgnorePool = choiceGroups is not null && payer.Game is { } game
            && ExchangeableTokens.NothingReadsThePool(game, ordered, openingReads);
        var anySource = filters.Length > 0 && (!readsBoard || readsIgnorePool || choiceReadsIgnorePool) && !NoGrouping
            && (boardReaders.Length == 0 || !manual && !everySource || readsIgnorePool)
            && (!manual || cost.HybridResolutions().All(way => way.PlainGeneric > Count(opening).Total));
        // Keep the original first visit to an identical pool. When a source
        // can tap for free or as part of a cost, its tapped bit no longer says
        // which happened. Merging different pools could then hide a better
        // rank, but revisiting identical ones would change the chosen plan.
        // A payment that must use every equal token keys on that number instead.
        var keysSpending = everySource && readsIgnorePool;
        var preserveSpending = keysSpending || choiceGroups is not null && plainGroups.Length > 0;
        var genericOnlyColors = filters.Length == 0 && (exchangeDepartures || readsIgnorePool ||
            choiceReadsIgnorePool && !manual && !everySource && required < 0) && !NoGrouping;
        var apart = genericOnlyColors || anySource && (keysSpending || firstWitness || plainGroups.Length == 0 || !ordered.Any(g =>
                g.Abilities.Any(FreeTap) && (chosenFromElsewhere.Contains(g.Source) || !g.Abilities.All(FreeTap))))
            ? KeptApart(cost, filters.Select(a => a.ExtraCost!.Mana!.ForPaymentBy(a.Controller)))
            : null;
        // A payment that uses every source (a named plan) is not searched past
        // the point where what is left cannot reach the cost.
        var bound = everySource ? OutputBound.On(options, ordered, cost, spend, openingReads, FreeTap) : null;
        var countsAllUsed = everySource && !OutputBoundOff.Value;
        // The per-state capacity check pays for itself on boards with shared
        // resources. Keep the original traversal of distinct sources.
        var remainingCapacity = choiceGroups is null ? null : capacity;
        var freeTapCapacity = remainingCapacity is null || plainGroups.Length == 0 || netDepartures is null ? null
            : NetManaCapacity.On(ordered, netDepartures, ability => FreeTap(ability) ? NetGain(ability) : 0);
        var gainPerSpend = freeTapCapacity is null ? 1
            : Math.Max(1, ordered.SelectMany(group => group.Abilities).Where(ability => !FreeTap(ability))
                .Select(NetGain).DefaultIfEmpty().Max());
        Func<bool> withinBudget = CanContinue;
        Func<ICard, object>? ordinaryChoiceKey = NoGrouping ? null : Equivalence;
        var starts = new List<IManaAbility[]> { Array.Empty<IManaAbility>() };
        if (plainGroups.Length > 0)
        {
            // The most spare mana a payment could spend: the cost and, when
            // each source is used once, a price for each source that has one.
            var usedOnce = !groups.Any(g => g.Repeated || ManaPaymentState.CanUseMoreThanOnce(g.Abilities));
            var most = usedOnce ? cost.MaximumManaPayment + priceLimit * (ordered.Length + 1) : reserve;
            // In a manual payment, or one that need not use every source, a
            // plain source is used for what the cost still needs or to feed a
            // price, as the search in order uses it.
            bool Needed(IManaAbility a) =>
                cost.HybridResolutions().Any(way => Helps(way, Count(opening), ProjectedManaAbility.CountsOf(a)));
            var plainSources = plainGroups.Select(g => g.Abilities).ToList();
            starts = PlainFrontier(plainSources, cost,
                NamedTypes(cost, filters.Select(a => a.ExtraCost!.Mana!.ForPaymentBy(a.Controller))), most, everySource,
                usable: a => everySource && !manual || filters.Length > 0 || Needed(a),
                idle: a => manual && !Needed(a),
                funds: Resources(plainSources, opening, lifeKeptBack, keepLastLife, fixedDamage).Budget,
                damage: fixedDamage,
                searchPaysLife: ordered.Any(g => g.Abilities.Any(a => a.ExtraCost is { Life: > 0, DamageToController: 0 })),
                canContinue: withinBudget, stateLimit: prompt is null ? int.MaxValue : stateLimit);

            // The plain picks are final. Even spending every unit and ignoring
            // restrictions cannot rescue a start below this limit (CR 601.2g).
            if (!NoGrouping && OpeningBoundsOutput(options, openingReads) && MaximumOrderedNet() is { } net)
            {
                var missing = cost.CheapestTotal - opening.Units.Length - net;
                if (missing > 0) starts.RemoveAll(steps => steps.Sum(a => ProjectedManaAbility.UnitsOf(a).Count) < missing);
            }

            long? MaximumOrderedNet()
            {
                if (usedOnce) return MostNet(ordered.Select(group => group.Abilities).ToArray());
                if (netCapacity is not null) return netCapacity.Maximum;
                if ((material?.Departures ?? departures) is not { } leaving) return null;
                var repeated = ordered.Where(group => group.Repeated || ManaPaymentState.CanUseMoreThanOnce(group.Abilities)).ToArray();
                if (repeated.Length == 0 || repeated.Any(group => group.Abilities.Any(ability =>
                        ManaPaymentState.SacrificeOf(ability)?.SacrificeCount is not > 0))) return null;

                // A repeatable sacrifice consumes at least one of the opening
                // victims. Multiple outlets share that bound (CR 601.2g).
                return MostNet(ordered.Except(repeated).Select(group => group.Abilities).ToArray())
                    + leaving.Count * repeated.Max(group => MostNet([group.Abilities]));
            }
        }

        // An offer needs only one witness, of any size: try first the starts
        // whose plain mana is nearest to what the cost takes. In order of
        // fewest plain sources, every start too small to pay is searched
        // through first (Treasures and Spawns beside twelve lands: about 800
        // states for each source the prompt lists); with the most first, a
        // start's spare mana must all feed a price before it is refused (a
        // Refractor beside thirty lands).
        var openingUnits = Count(opening).Total;
        var order = firstWitness
            ? starts.Select((steps, found) => (steps, found))
                .OrderBy(s => Math.Abs(cost.CheapestTotal - openingUnits
                    - s.steps.Sum(step => ProjectedManaAbility.CountsOf(step).Total)))
                .ThenBy(s => s.steps.Length).ThenBy(s => s.found).Select(s => s.steps)
            : starts;
        foreach (var steps in order)
        {
            if (Stopped()) break;
            // Outside an offer, fewest plain sources first: a later start uses at least as many.
            if (best != null && (firstWitness || steps.Length > best.Count)) break;
            if (After(initial, steps, spend, keepLastLife, reservedLife, openingReads, leaveUndecided) is not { } taken) continue;
            // #5903 — the steps decided ahead may be ordered around the search's
            // own (Ahead).
            // CR 605.4a. Moving later life payments ahead of ordinary taps
            // cannot move them ahead of the earlier life payments' triggers.
            var alreadyDealt = fixedDamage is { LastHit: > 0 }
                ? steps.Count(ManaPaymentState.PaysLifeAhead) * fixedDamage.LastHit : 0;
            var start = taken.DecidedAhead(!keepLastLife && lifeKeptBack == 0 ? taken.Damage - alreadyDealt : 0);
            path.Clear();
            path.AddRange(steps);
            failed.Clear();
            if (witnessOnly && filters.Length > 0)
            {
                // Offers only need an executable witness. Try a payment funded
                // by a small number of feeders before exploring larger chains.
                depthLimit = cost.MaximumManaPayment + priceLimit + 1 + steps.Length;
                Visit(start);
                if (best != null || Stopped()) break;
                failed.Clear();
                depthLimit = int.MaxValue;
            }
            Visit(start);
        }
        prompt?.Spend(LastSearchStates);
        if (exhausted is not null || best is null && LastSearchStates >= stateLimit)
        {
            stop = new(exhausted ?? "state budget", orderedStates, work);
            prompt?.Record(stop);
            // A question cut at its caller's own limit is reported when that caller tells a stop from a "no".
            if (prompt is null && !availabilityShare.IsAvailability && (exhausted is not null || limitStatus is not null)) ReportOrderedLimit(payer, cost, stop, best is not null);
            // CR 601.2g-h. A payment found before the limit is legal. Only a
            // cheaper one can have been missed. Without one, ask for any legal
            // payment, as the offer did: that search merges more positions.
            if (best is null && !firstWitness && prompt?.Remaining != 0)
                return FindOrderedPayment(opening, options, cost, spend, everySource, required, manual, keepLastLife, reservedLife,
                    out stop, anyWitness: true, fixedDamage, openingReads, stateLimit, sourcesOnly, limitStatus,
                    namedSources: namedSources);
            if (best is null)
            {
                if (limitStatus is not null) limitStatus.Reached = true;
                return null;
            }
        }
        else if (undecided && best is null)
        {
            // CR 601.2g. An order whose board can't be projected was left out, so this is no proof either.
            stop = new("board not projected", orderedStates, work);
            prompt?.Record(stop);
            if (prompt is null && !availabilityShare.IsAvailability) ReportOrderedLimit(payer, cost, stop, hasWitness: false);
            if (limitStatus is not null) limitStatus.Reached = true;
            return null;
        }
        // Without a dependent characteristic read, place the life payments before damage.
        return best != null && plainGroups.Length > 0 && !preserveCostOrder && best.Exists(TakesResources)
            ? best.OrderBy(Ahead).ToList() : best;

        bool Stopped() => exhausted is not null || LastSearchStates >= stateLimit;

        bool CanContinue()
        {
            if (Stopped()) return false;
            if (NoGrouping || ++work <= workLimit) return true;
            exhausted = "work budget";
            return false;
        }

        ManaCounts Count(ManaPool pool) => spend is { } context ? pool.CountsFor(context) : pool.Counts;

        // What a payment of `total` sources that reaches `state` costs; less is
        // better. Fewest sources; then, among payments of several starts, as
        // the compact search ranks them (#5798): least life and damage, then
        // least energy, then the fewest sources that spend more than a tap (a
        // mana price, a counter, a sacrifice). Named plans compare life even
        // when every source needs ordering (CR 119.4, 120.3).
        (int Total, int Life, int Energy, int Spending) Rank(int total, ManaPaymentState state) =>
            plainGroups.Length == 0 ? (total, everySource ? initial.Life - state.Life + state.Damage : 0, 0, 0)
            : (total, initial.Life - state.Life + state.Damage, initial.Energy - state.Energy, Spending());

        static bool FreeTap(IManaAbility step) =>
            step.TapsAsCost && IsFree(step) && ManaPaymentState.ReasonFor(step) == OrderedReason.None;

        static int NetGain(IManaAbility ability) =>
            ProjectedManaAbility.UnitsOf(ability).Count - (ability.ExtraCost?.Mana?.CheapestTotal ?? 0);

        // The steps so far that are more than a tap for mana.
        int Spending()
        {
            var count = 0;
            foreach (var step in path)
                if (!FreeTap(step)) count++;
            return count;
        }

        // Whether a payment of at least `total` sources from here could beat the best.
        // Once a witness is found, a question that needs only one is answered.
        bool CanImprove(int total, ManaPaymentState state)
        {
            if (best == null) return true;
            if (firstWitness) return false;
            var least = Rank(countsAllUsed ? Math.Max(total, AllUsed()) : total, state);
            if (least.Total == bestRank.Total && plainGroups.Length > 0)
            {
                // Each gain that the remaining free taps cannot cover has to
                // come from a step that counts toward the spending rank.
                var spending = bound?.LeastSpending(state, pending) ?? 0;
                if (freeTapCapacity is not null)
                {
                    var unfunded = Math.Max(0, cost.CheapestTotal - state.Pool.Units.Length - freeTapCapacity.Remaining(state));
                    spending = Math.Max(spending, (int)((unfunded + gainPerSpend - 1) / gainPerSpend));
                }
                least.Spending += spending;
            }
            return least.CompareTo(bestRank) < 0;
        }

        // A payment that uses every source is at least this long.
        int AllUsed()
        {
            var count = path.Count;
            foreach (var left in pending.Values) count += left;
            return count;
        }

        // A cost can enable a later read even if the mana it creates is unused.
        bool MayEnableLaterRead(IManaAbility ability) => orderedPayment
            || preserveCostOrder && !OnlyTapsAndPaysMana(ability) || (readsSourceCounters
            && ability.ExtraCost is { PlacedCounter: not null } or { RemovedCounter: not null });

        object Equivalence(ICard source)
        {
            if (NoGrouping) return source;
            if (readsBoard || groupSensitive || source is not Permanent { IsToken: true } token || producers.Contains(source)
                || nominated?.Contains(source) == true
                || token.Abilities.Any() || tapCosts.Any(tap => tap.Requirement.TotalPower != null))
                return source;
            if (equivalent.TryGetValue(source, out var key)) return key;
            var eligibility = string.Concat(sacrificeEligible.Concat(tapEligible).Select(set => set.Contains(token) ? '1' : '0'));
            return equivalent[source] = (source.Name, token.IsTapped, eligibility);
        }

        void Visit(ManaPaymentState state, string? knownKey = null)
        {
            if (Stopped() || !CanImprove(path.Count, state)) return;
            var counts = Count(state.Pool);
            var pays = counts.CanPay(cost);
            if (pays && pending.Values.All(n => n == 0) && state.CanFinish(spend, reservedLife, keepLastLife, leaveUndecided))
            {
                if (!manual || AllCanHelp()) (best, bestRank) = (path.ToList(), Rank(path.Count, state));
                return;
            }
            if (path.Count == depthLimit || !CanImprove(path.Count + 1, state)) return;
            if (bound?.CanReach(state, counts, pending) == false) return;
            if (netCapacity is not null && state.Pool.Units.Length + netCapacity.Remaining(state) < cost.CheapestTotal)
                return;
            foreach (var (type, count, pipBound) in repeatedPipBounds)
                if (state.Pool.Count(type) + pipBound.Remaining(state) < count) return;
            if (remainingCapacity is not null && (remainingCapacity.LeastActivations(state) is not { } least
                || !CanImprove(path.Count + Math.Max(1, least), state))) return;

            if (orderedStates >= orderedLimit || !NoGrouping && path.Count >= OrderedDepthLimit)
            {
                exhausted = orderedStates >= orderedLimit ? "state budget" : "depth budget";
                return;
            }
            var resources = knownKey ?? ResourceKey(state);
            var key = preserveSpending ? $"{resources}:{Spending()}" : resources;
            if (failed.TryGetValue(key, out var seen) && seen <= path.Count || !active.Add(key)) return;
            // This limits the memo's memory. Once full, keep searching with
            // the entries already stored so no legal payment is discarded.
            if (failed.Count < EffectiveSearchBudget) failed[key] = path.Count;
            orderedStates++;
            LastSearchStates++;
            SearchStatesTotal++;
            OrderedSearchStatesTotal++;
            // Find a short witness before exploring ways to build up filter mana.
            // In particular, a ready filter and an Island can pay {U}{U} without
            // trying every subset of the other lands that could also feed it.
            var triedTaps = new HashSet<(int Group, int Ability)>();
            var candidates = shown.Where(step => !state.IsUnavailable(step.Source)
                && (!step.Ability.TapsAsCost || !state.Tapped.Contains(step.Source))
                && (!alike.TryGetValue(step.Source, out var same) || triedTaps.Add((same, step.At)))).Select(step =>
            {
                var contributes = !pays && cost.HybridResolutions().Any(plain => Helps(plain, counts, step.Makes));
                return (step.Source, step.Ability, Required: pending[step.Source] > 0, Contributes: contributes);
            }).OrderByDescending(step => step.Required).ThenByDescending(step => step.Contributes)
                .ThenByDescending(step => step.Ability.ExtraCost?.Mana != null).ToList();
            // A tapped creature can still be sacrificed (CR 601.2g). Its
            // untapped classmate may still tap for its own mana first.
            object ChoiceKey(ICard card) => choiceGroups!.TryGetValue(card, out var kind)
                ? (kind, state.Tapped.Contains(card)) : Equivalence(card);

            Func<ICard, object>? costChoiceKey = choiceGroups is null ? ordinaryChoiceKey : ChoiceKey;
            foreach (var (source, ability, stillRequired, contributes) in candidates)
            {
                if (Stopped() || firstWitness && best != null) break;
                if (!stillRequired && IsSaturated(state, ability)) continue;
                // CR 106.4, 605.3a. An activation can change the projected read
                // of a later one even if all of its own mana stays in the pool.
                if (!contributes && !MayEnableLaterRead(ability)
                    && !(state.HasPaidResource && ManaPaymentState.HasVariableOutput(ability))
                    && !ProjectedManaAbility.UnitsOf(ability).Any(u => filterSpends.Any(u.CanSpendOn))
                    && (!stillRequired || manual && !cost.HybridResolutions().Any(plain => Helps(plain, Count(opening), ProjectedManaAbility.CountsOf(ability)))))
                    continue;
                foreach (var (step, next) in state.Advance(ability, spend, keepLastLife: keepLastLife,
                             reservedLife: reservedLife, equivalent: costChoiceKey, demand: cost.MaximumManaPayment,
                             anySource: anySource, openingReads: openingReads, canContinue: withinBudget,
                             undecided: leaveUndecided))
                {
                    if (Stopped() || firstWitness && best != null) break;
                    if (!CanContinue()) break;
                    // A neutral conversion must change a resource or the
                    // usable pool. Clamping the count also bounds a loop
                    // that only produces unusable surplus.
                    var nextKey = stillRequired ? null : ResourceKey(next);
                    if (nextKey == resources) continue;
                    if (stillRequired) pending[source]--;
                    path.Add(step);
                    // Pending required uses depend on the step just added.
                    // Otherwise the key was already computed.
                    Visit(next, nextKey);
                    path.RemoveAt(path.Count - 1);
                    if (stillRequired) pending[source]++;
                }
            }
            active.Remove(key);
        }

        // #5903 — a repeatable life payment (Channel) whose mana the pool already
        // holds as much of as any payment could use only loses life: without
        // this its chain is as long as the life total.
        bool IsSaturated(ManaPaymentState state, IManaAbility ability) =>
            ManaPaymentState.MayRepeat(ability) && ManaPaymentState.PaysLifeAhead(ability)
            && ProjectedManaAbility.UnitsOf(ability).All(made => state.Pool.Units.Count(held => held.Color == made.Color
                && held.Restriction == made.Restriction && held.Snow == made.Snow) >= reserve);

        bool AllCanHelp()
        {
            var available = opening.Units.ToList();
            foreach (var filter in path.OfType<ProjectedManaAbility>())
                if (filter.ActivationPayment is { } paid)
                    foreach (var unit in paid) available.Remove(unit);
            var counts = ManaPool.CountOf(available.Where(u => spend is null || u.CanSpendOn(spend.Value)));
            for (var i = 0; i < path.Count; i++)
            {
                var output = ProjectedManaAbility.UnitsOf(path[i]);
                if (path.Skip(i + 1).OfType<ProjectedManaAbility>().Any(p => p.ActivationPayment?.Any(output.Contains) == true))
                    continue;
                var usable = ManaPool.CountOf(output.Where(u => spend is null || u.CanSpendOn(spend.Value)));
                if (!usable.IsEmpty && cost.HybridResolutions().Any(plain => Helps(plain, counts, usable))) continue;
                // An order left out of this check only keeps a source the payment might do without: it still pays.
                if (MayEnableLaterRead(path[i]) && !CanPayWithout(i, 0, initial) && exhausted is null) continue;
                return false;
            }
            return true;
        }

        // CR 106.4, 605.3a. A named activation can leave all of its mana floating
        // and still be necessary for another activation's condition or production.
        bool CanPayWithout(int omitted, int at, ManaPaymentState state)
        {
            if (at == omitted) at++;
            if (at == path.Count)
                return Count(state.Pool).CanPay(cost) && state.CanFinish(spend, reservedLife, keepLastLife);
            if (!CanContinue()) return false;
            var step = path[at];
            var objects = (step as ProjectedManaAbility)?.CostObjects;
            foreach (var (_, next) in state.Advance(step, spend, objects: objects, keepLastLife: keepLastLife,
                         reservedLife: reservedLife, demand: cost.MaximumManaPayment, anySource: true, recomputeOutput: true, canContinue: withinBudget))
                if (CanPayWithout(omitted, at + 1, next)) return true;
            return false;
        }

        // One position's resources. Visit adds what the steps so far spent, which the state does not hold.
        string ResourceKey(ManaPaymentState state)
        {
            var key = keyText.Clear();
            key.Append(state.HasPaidResource).Append('/').Append(state.HasUnprojectedMana)
                .Append('/').Append(state.Life).Append('/').Append(state.Damage).Append('/').Append(state.Energy)
                .Append('/').Append(state.UncertainDamage).Append(':');
            foreach (var path in state.DamagePaths) key.Append(path.Key).Append(';');
            key.Append(':');
            WriteObjectCounts(choiceGroups is null ? state.Tapped : state.Tapped.Where(card =>
                !choiceGroups.ContainsKey(card) || !state.Unavailable.Contains(card)));
            key.Append(':');
            WriteObjectCounts(state.Unavailable);
            key.Append(':');
            foreach (var id in state.ReservedByOpaqueCost.Select(Ordinal).Order()) key.Append(id).Append(',');
            key.Append(':');
            foreach (var entry in state.CounterChanges.OrderBy(e => Ordinal(e.Key.Item1)).ThenBy(e => e.Key.Item2.Name, StringComparer.Ordinal))
                key.Append(Ordinal(entry.Key.Item1)).Append('/').Append(entry.Key.Item2.Name).Append('/').Append(entry.Value).Append(',');
            key.Append(':');
            foreach (var line in state.UsedThisTurn.OrderBy(line => Ordinal(line.Item1)).ThenBy(line => line.Item2, StringComparer.Ordinal))
                key.Append(Ordinal(line.Item1)).Append('/').Append(line.Item2).Append(',');
            key.Append(':');
            keyUnits.Clear();
            foreach (var unit in state.Pool.Units) keyUnits.Add((Kind(unit), Restriction(unit.Restriction), unit.Snow));
            keyUnits.Sort();
            for (int first = 0, end; first < keyUnits.Count; first = end)
            {
                var (kind, restriction, snow) = keyUnits[first];
                for (end = first + 1; end < keyUnits.Count && keyUnits[end] == keyUnits[first];) end++;
                key.Append(kind).Append('/').Append(restriction).Append(snow ? "s" : "").Append('/')
                    .Append(Math.Min(reserve, end - first)).Append(',');
            }
            key.Append(':');
            if (everySource || required >= 0)
                foreach (var count in pending.Values) key.Append(count).Append(',');
            return key.ToString();

            void WriteObjectCounts(IEnumerable<ICard> objects)
            {
                keyIds.Clear();
                foreach (var card in objects) keyIds.Add(Ordinal(card));
                keyIds.Sort();
                var last = -1;
                var count = 0;
                foreach (var id in keyIds)
                {
                    if (id != last)
                    {
                        WriteCount();
                        last = id;
                        count = 0;
                    }
                    count++;
                }
                WriteCount();

                void WriteCount()
                {
                    if (count == 0) return;
                    key.Append(last);
                    if (count > 1) key.Append('/').Append(count);
                    key.Append(',');
                }
            }
        }

        // Each duration has its own range of mana types (CR 500.5). Within
        // that range -1 is the type whose color only pays generic costs.
        int Kind(ManaUnit unit)
        {
            var type = apart is null || unit.Restriction is not null || apart[Array.IndexOf(ManaTypes, unit.Color)]
                ? (int)unit.Color : -1;
            return type + (int)unit.Lasts * (ManaTypes.Length + 1);
        }

        int Ordinal(ICard source)
        {
            object key = alike.TryGetValue(source, out var same) ? same : source;
            if (!ordinals.TryGetValue(key, out var id)) ordinals.Add(key, id = ordinals.Count);
            return id;
        }

        int Restriction(SpendRestriction? restriction)
        {
            if (restriction == null) return 0;
            if (!restrictions.TryGetValue(restriction, out var id)) restrictions.Add(restriction, id = restrictions.Count + 1);
            return id;
        }
    }

    private sealed class OrderedManaSearchLimitException(string message) : InvalidOperationException(message);

    internal static void ReportOrderedLimit(Player payer, ManaCost cost, OrderedSearchStop stop, bool hasWitness)
    {
        const string key = "Ordered mana search limit";
        var players = payer.Game?.Players ?? [payer];
        var board = string.Join(" | ", players.Select((player, seat) =>
            $"seat {seat + 1}{(ReferenceEquals(player, payer) ? " (payer)" : "")}: "
            + string.Join(", ", player.Zones.Battlefield.CardsView.Select(card =>
                (card is Permanent { IsFaceDown: true } ? "face-down permanent" : card.Name)
                + (card is Permanent { IsTapped: true } ? " (tapped)" : "")))));
        var question = $"{key} on turn {payer.Game?.TurnNumber} for {cost.ToBraceString()}. Pool {payer.ManaPool.Counts}. {board}";
        Game.EngineDiagnostics.ReportOnce(payer, question,
            new OrderedManaSearchLimitException($"Ordered mana search stopped at {stop.States} states and {stop.Work} search steps ({stop.Reason}, witness: {hasWitness})."),
            question);
    }

    public bool AutoPayDeclinesOnlyForLastLife(Players.Player payer, ManaCost cost)
    {
        ArgumentNullException.ThrowIfNull(payer);
        ArgumentNullException.ThrowIfNull(cost);
        return payer.AutoPayKeepsLastLife
            && !payer.ManaPool.CanPay(cost)
            && !TryAutoSelectSources(payer, cost, out _)
            && TrySelectSourcesAllowing(payer, cost, a => CostsLastLife(a, payer) && !a.CostSacrificesOrDiscards, out _);
    }

    internal static bool CouldActivateInSequence(IManaAbility ability, Players.Player payer)
    {
        // A payment taps a source for mana (CR 601.2g), never for nothing (CR 106.5).
        if (ManaAbility.CannotFundAPayment(ability)) return false;
        if (Rules.ActivationPermission.WhyNot(ManaPaymentState.BaseAbility(ability), payer) is not null)
            return false;
        // What lands could produce only shrinks during a payment (CR 106.7), so it is asked now.
        if (ManaPaymentState.BaseAbility(ability) is not ManaAbility
                { ConditionRead.From: not (ManaReadFrom.FixedChoice or ManaReadFrom.CouldProduce) })
            return CouldActivateWithFeeder(ability) || CanChangeMaterialChoices(ability) && CanStartActivation(ability);
        // A declared condition can become true during payment. Advance tests it
        // for each occurrence. Intrinsic restrictions still apply to the source.
        return CanStartActivation(ability);
    }

    private static bool CanStartActivation(IManaAbility ability) =>
        !Rules.ActivatedAbilityRestrictions.IsManaAbilityRestricted(ability) && !ability.IsUsedUpThisTurn
            && (!ability.TapsAsCost || ability.Source is Permanent { IsTapped: false }
                && SummoningSicknessTapGate.CanTapForAbility(ability.Source));

    internal static bool CouldActivate(IManaAbility ability, Players.Player payer) =>
        Rules.ActivationPermission.WhyNot(ManaPaymentState.BaseAbility(ability), payer) is null
        && CouldActivateWithFeeder(ability);

    private static bool CouldActivateWithFeeder(IManaAbility ability)
    {
        // CR 605.1a, 602.5 — a mana ability a static says can't be activated is not a source,
        // whatever it costs: this branch skips CanActivate, so it asks the restriction itself.
        if (Majik.Core.Rules.ActivatedAbilityRestrictions.IsManaAbilityRestricted(ability)) return false;
        // CR 602.5b — nor is one that has had its activation this turn.
        if (ability.IsUsedUpThisTurn) return false;
        if (ability.ExtraCost is { Mana: not null } price)
            return ManaPaymentState.BaseAbility(ability) is not ManaAbility { ConditionRead.IsNever: true }
                && (!ability.TapsAsCost || SummoningSicknessTapGate.CanTapForAbility(ability.Source))
                && price.Energy <= ability.Controller.EnergyCounters
                && (price.Life == 0 || price.DamageToController > 0 || Rules.LifePayment.CanPay(ability.Controller, price.Life))
                && (ability.Source is not Permanent p || ((!ability.TapsAsCost || !p.IsTapped) && p.IsPresentOnBattlefield));
        try { return ability.CanActivate(); }
        catch (InvalidOperationException) { return false; }
    }

    /// <summary>CR 119.4, 119.8 — whether activating <paramref name="ability"/>
    /// would cost <paramref name="payer"/> their last life (life paid, or the
    /// damage a painland or City of Brass deals) when they keep it from auto-pay
    /// (<see cref="Players.Player.AutoPayKeepsLastLife"/>, a person's seat).
    /// Auto-pay does not choose it; the player may name it.</summary>
    internal static bool CostsLastLife(IManaAbility ability, Players.Player payer) =>
        payer.AutoPayKeepsLastLife && ManaAbilityCosts.LifeLost(ability) is var life && life > 0 && life >= payer.LifeTotal;

}
