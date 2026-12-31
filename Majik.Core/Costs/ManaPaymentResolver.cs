using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Mana;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.ValueObjects;

namespace Majik.Core.Costs;

/// <summary>
/// Activates a player's chosen mana sources (lands, mana abilities), adds the
/// generated mana into the player's pool, then attempts to pay the cost
/// from the pool. Atomic: if cost can't be paid, no sources are tapped.
/// </summary>
public sealed partial class ManaPaymentResolver
{
    private readonly ContinuousEffectsService? _layers;
    // CR 605 — where a tapped source's ManaAbilityActivatedEvent is published.
    private readonly Majik.Core.Events.IEventBus? _eventBus;

    /// <summary>
    /// Construct a resolver. When <paramref name="layers"/> is supplied,
    /// each source's mana abilities are derived via
    /// <see cref="EffectiveManaAbilities.For"/> so CR 305.6 retyping
    /// (Blood Moon, Spreading Seas, etc.) is honoured. When null, the
    /// resolver falls back to the printed mana abilities — preserves
    /// behaviour for callers (and tests) that don't have a layer service.
    /// </summary>
    /// <param name="eventBus">Where each source the payment taps publishes its
    /// ManaAbilityActivatedEvent (CR 605), exactly as a manual activation does.
    /// Null in harnesses without a bus.</param>
    public ManaPaymentResolver(ContinuousEffectsService? layers = null, Majik.Core.Events.IEventBus? eventBus = null)
    {
        _layers = layers;
        _eventBus = eventBus;
    }

    /// <summary>
    /// Portal "Auto-pay" support. The portal's mana-cost prompt offers an
    /// Auto-pay button that returns a <see cref="SourceChoice"/> with an EMPTY
    /// source list, meaning "tap my untapped lands for me". Greedily selects
    /// untapped mana sources <paramref name="payer"/> controls so that —
    /// combined with the player's current floating pool — the
    /// <paramref name="cost"/> can be paid, and returns them packaged as a
    /// <see cref="SourceChoice"/> (no source is tapped here:
    /// <see cref="Majik.Core.Payments.Payment"/> plans and pays).
    ///
    /// <para>A hybrid pip (CR 107.4e) is paid by one of its halves: every
    /// plain resolution of the cost is tried and the fewest sources win.
    /// Phyrexian pips need the player's choice of mana or life (#3885): those
    /// costs return <c>false</c> with <see cref="SourceChoice.Empty"/>. Returns
    /// <c>false</c> when the floating pool plus the available untapped
    /// sources still can't cover the cost.</para>
    ///
    /// <para>Mana abilities are derived via
    /// <see cref="EffectiveManaAbilities.For"/> (the same path a payment
    /// uses) so CR 305.6 retyping (Blood Moon, Spreading Seas) and
    /// summoning-sickness gating (CR 605.3a — creature mana sources) are
    /// honoured. Lands aren't summoning-sick, so their abilities activate
    /// freely.</para>
    /// </summary>
    /// <summary>
    /// CR 601.2g — the cast path's affordability check: the floating pool
    /// covers <paramref name="cost"/>, or it can be covered with auto-selected
    /// untapped sources (<see cref="TryAutoSelectSources"/>). Probes only.
    /// </summary>
    public bool CanAfford(Player payer, ManaCost cost) =>
        payer.ManaPool.CanPay(cost.ForPaymentBy(payer)) || TryAutoSelectSources(payer, cost, out _);

    /// <summary>
    /// <see cref="CanAfford(Player, ManaCost)"/> for casting <paramref name="spell"/>:
    /// floating mana and sources count only as far as the spell may spend
    /// them (CR 106.4).
    /// </summary>
    public bool CanAfford(Player payer, ManaCost cost, ICard spell) =>
        CanAfford(payer, cost, ManaSpendContext.ForProspectiveCast(spell, payer));

    /// <summary><see cref="CanAfford(Player, ManaCost, ICard)"/> under
    /// <paramref name="spend"/>, which may also withhold sources the same
    /// cast uses another way (<see cref="ManaSpendContext.Withholds"/>).</summary>
    public bool CanAfford(Player payer, ManaCost cost, ManaSpendContext spend) =>
        payer.SpendablePool(spend).CanPay(cost.ForPaymentBy(payer)) || TryAutoSelectSources(payer, cost, out _, exclude: null, spend);

    /// <summary>The mana ability each source in <paramref name="payment"/>
    /// activates to pay <paramref name="matchCost"/>, or null when the sources
    /// cannot pay it together with the floating pool (nothing is tapped), so
    /// offering, planning and producing pick the same abilities.</summary>
    private List<IManaAbility>? PickAbilities(Player payer, ManaCost matchCost, SourceChoice payment, ManaSpendContext? spend = null)
        => PickAbilities(payer, matchCost, payment, spend, out _);

    /// <summary><see cref="PickAbilities(Player, ManaCost, SourceChoice, ManaSpendContext?)"/>,
    /// also reporting the Phyrexian pips the payment pays with life
    /// (<see cref="PhyrexianLifeSplits"/>).</summary>
    private List<IManaAbility>? PickAbilities(Player payer, ManaCost matchCost, SourceChoice payment, ManaSpendContext? spend,
        out IReadOnlyList<ManaColor> life)
    {
        life = Array.Empty<ManaColor>();
        foreach (var split in PhyrexianLifeSplits(payer, matchCost, payment))
        {
            // CR 107.4e — a hybrid pip is paid by one of its halves: the sources
            // pay the cost when they pay one of its plain resolutions.
            var spellCost = matchCost.PayPhyrexian(split);
            var permitted = spellCost.ForPaymentBy(payer);
            IEnumerable<ManaCost> alternatives = permitted.HasSpendColors ? [permitted] : spellCost.HybridResolutions();
            foreach (var plain in alternatives)
            {
                if (PickAbilitiesPlain(payer, plain, payment, spend, 2 * split.Count) is { } picked)
                {
                    life = split;
                    return picked;
                }
            }
        }
        return null;
    }

    /// <summary>
    /// CR 107.4f / 601.2h / 119.4 — the ways <paramref name="payment"/> may pay
    /// the Phyrexian pips of <paramref name="cost"/>, each as the colours paid
    /// with 2 life (the others are paid with mana of their colour). The
    /// player's choice (<see cref="SourceChoice.PhyrexianLife"/>) is the only
    /// way when made, if the player can pay that life. Left to the payment:
    /// fewest life first, so mana pays a pip whenever the sources can, and
    /// never a split whose life would lose the game (a player who wants that
    /// names it). A cost with no Phyrexian pip has the one empty split.
    /// </summary>
    internal static IEnumerable<IReadOnlyList<ManaColor>> PhyrexianLifeSplits(Player payer, ManaCost cost, SourceChoice payment)
    {
        if (cost.PhyrexianPips.Count == 0)
        {
            yield return Array.Empty<ManaColor>();
            yield break;
        }
        if (payment.PhyrexianLife is { } chosen)
        {
            if (cost.HasPhyrexianPips(chosen) && Majik.Core.Rules.LifePayment.CanPay(payer, 2 * chosen.Count))
                yield return chosen;
            yield break;
        }
        foreach (var split in cost.PhyrexianSplits())
        {
            var life = 2 * split.Count;
            if (Majik.Core.Rules.LifePayment.CanPay(payer, life) && !Majik.Core.Rules.LifePayment.IsLethal(payer, life))
                yield return split;
        }
    }

    private List<IManaAbility>? PickAbilitiesPlain(Player payer, ManaCost matchCost, SourceChoice payment, ManaSpendContext? spend, int reservedLife)
    {
        var optionsPerSource = new List<IReadOnlyList<IManaAbility>>(payment.Sources.Count);
        foreach (var src in payment.Sources)
        {
            var options = Payments.Payment.AbilitiesOf(src, _layers ?? Payments.PaymentContext.For(payer).Layers);
            if (options.Count == 0)
                throw new InvalidOperationException($"{src.Name} has no mana ability.");
            // CR 605.3a — only an ability that can be activated now is a
            // payment option (it threw "Cannot activate mana ability" when the
            // pick landed on one that could not, which rewound the cast).
            // A named source pays through an ability that sacrifices or
            // discards only when none of its other abilities will do.
            // #4023 — and through one that costs the last life only then;
            // #3949 — an ability that costs mana is judged before the other
            // sources have made the mana for it.
            var activatable = options.Where(o => (spend is null || !spend.Value.Withholds(o)) && CouldActivateInSequence(o, payer))
                .SelectMany(o => ProjectedManaAbility.For(o, spend, includeFeeders: true, demand: matchCost.MaximumManaPayment))
                .OrderBy(o => o.CostSacrificesOrDiscards).ThenBy(o => CostsLastLife(o, payer))
                .ThenBy(CostRank).ToList(); // #4075 — a free ability before one with a cost, the cheapest cost first
            if (activatable.Count == 0) return null;
            optionsPerSource.Add(activatable);
        }

        var assigned = FindPayment(payer.ManaPool, optionsPerSource, matchCost, spend, everySource: true, out _,
            reservedLife: reservedLife, namedSources: true);
        // #4384 — a named source pays with its mana that affects the spell.
        return assigned is null || reservedLife > 0 || NeedsOrderedSearch(optionsPerSource, spend)
            ? assigned : PreferRiderAbilities(payer, matchCost, optionsPerSource, spend, assigned);
    }

    /// <summary>
    /// Whether the sources in <paramref name="payment"/>, with the floating
    /// pool, can pay <paramref name="cost"/> under <paramref name="spend"/>.
    /// Probes only: nothing is tapped.
    /// </summary>
    internal bool CanProduceFor(Player payer, ManaCost cost, SourceChoice payment, ManaSpendContext? spend = null)
    {
        ArgumentNullException.ThrowIfNull(payer);
        ArgumentNullException.ThrowIfNull(cost);
        ArgumentNullException.ThrowIfNull(payment);
        try { return PickAbilities(payer, cost, payment, spend) is not null; }
        catch (InvalidOperationException) { return false; } // a chosen source has no mana ability
    }

    /// <summary>CR 106.4 — a mana ability whose mana <paramref name="spend"/> may
    /// spend. No spend context: every ability (the spell path checks its
    /// restrictions at payment).</summary>
    private static bool Permitted(IManaAbility ability, ManaSpendContext? spend) =>
        spend is not { } s || (!s.Withholds(ability) && ProjectedManaAbility.For(ability, spend).Any());

    /// <summary>#4075 — a mana ability whose only cost is tapping its source
    /// (no life, damage, mana, sacrifice or other cost).</summary>
    internal static bool IsFree(IManaAbility ability) =>
        ability.ExtraCost is null && !ability.HasAdditionalCost && !ability.CostSacrificesOrDiscards;

    /// <summary>Whether <paramref name="ability"/> costs its controller nothing:
    /// it is free, and tapping its source neither costs them life nor destroys it
    /// (<see cref="ManaAbilityCosts.TapDamage"/>, <see cref="ManaAbilityCosts.TapDestroys"/>). What auto-pay prefers;
    /// <see cref="IsFree"/> is what the payment itself takes.</summary>
    internal static bool CostsNothing(IManaAbility ability) => IsFree(ability) && ManaAbilityCosts.TapDamage(ability) == 0
        && !ManaAbilityCosts.TapDestroys(ability);

    /// <summary>
    /// #4075 — the order in which auto-pay spends costs, cheapest first; the
    /// one place it is stated. 0: free (tapping only). 1: mana from the pool
    /// (a Signet's {1}). Then life (Sunbaked Canyon, Mana Confluence, a
    /// Talisman's coloured mana), less before more; then damage to you (a
    /// painland, or City of Brass by its trigger), less before more; then a source an Aura destroys
    /// as it is tapped (Blight); then any other declared cost. An undeclared additional cost ranks last. Sacrifices and discards
    /// are never auto-paid (the player names them).
    /// </summary>
    internal static int CostRank(IManaAbility ability) =>
        IsFree(ability) ? ManaAbilityCosts.TapDestroys(ability) ? 290
            : ManaAbilityCosts.TapDamage(ability) is > 0 and var dealt ? 200 + dealt : 0
        : ability.ExtraCost switch
        {
            { Mana: not null, Life: 0, Other: null } => 1,
            // Energy before life or damage: a player is out of the game without life, never without energy.
            { Mana: null, Life: 0, DamageToController: 0, Energy: > 0 and var energy } => 50 + energy,
            { Mana: null, Life: > 0 and var life, Other: null } => 100 + life,
            { Mana: null, Life: > 0 and var damage } => 200 + damage,
            not null => 300,
            null => 400,
        };

    /// <summary>
    /// The order in which auto-pay taps sources for the same cost, lowest first;
    /// the one place it is stated (<see cref="KeepCreatures"/> applies it). 0: not
    /// a creature (a land that is animated is one). Then the creatures: 1, one that
    /// can neither attack this turn nor block; 2, one that cannot attack this turn
    /// but could block; 3, one that could still attack. It cannot attack this turn
    /// when its controller is not the active player, attackers have been declared
    /// this turn, or the attack itself is not legal (CR 508.1a, 702.3b); whether it
    /// could block is asked of the block rules (CR 509.1a).
    /// </summary>
    internal int CreatureRank(ICard source, Player payer)
    {
        if (source is not Permanent creature || !creature.IsEffectivelyCreature()) return 0;
        var services = payer.Game?.Services;
        var effects = _layers ?? services?.Effects;
        if (services is not null && (services.Effects.ActivePlayer is null || ReferenceEquals(services.Effects.ActivePlayer, payer))
            && services.TurnState.AttackersDeclaredThisTurn == 0
            && Combat.BlockLegality.CanAttack(creature, out _, effects)) return 3;
        var answers = default(DeclarationAnswers);
        return Combat.BlockLegality.BlockerRefusal(creature, effects, ref answers) is null ? 2 : 1;
    }

    internal static bool SafeCanActivate(IManaAbility ability)
    {
        try { return ability.CanActivate(); }
        catch (InvalidOperationException) { return false; }
    }

    /// <summary>#4492 — the mana <paramref name="ability"/> made, or null when
    /// its activation was refused (its mana or energy cost could not be paid,
    /// CR 602.2b, 734.1). The payment then fails like any other short payment
    /// and the caller reverses it, instead of the throw tearing the cast
    /// down halfway.</summary>
    internal async ValueTask<ManaCost?> TryProduceAsync(IManaAbility ability, Player payer,
        Majik.Core.Game.GameContext? view, CancellationToken ct, Action retain)
    {
        var projected = ability as ProjectedManaAbility;
        var original = projected?.Ability ?? ability;
        var chosen = projected?.CostObjects;
        try
        {
            if (Rules.ActivationPermission.WhyNot(Payments.ManaPaymentState.BaseAbility(original), payer) is not null)
                return null;
            if (!Payments.ManaPaymentState.Start(payer)
                .Advance(ability, spend: null, mana: projected?.ActivationPayment, objects: chosen).Any())
                return null;
            if (chosen != null) Payments.ManaPaymentState.ApplyChoice(original, chosen);
            return await Services.ManaAbilityActivator.ProduceAsync(original, payer,
                _eventBus, projected?.Bundle.Choices, view, ct, retain, projected?.ActivationPayment).ConfigureAwait(false);
        }
        finally
        {
            if (chosen != null) Payments.ManaPaymentState.ApplyChoice(original, null);
        }
    }

    internal bool TryAutoSelectSources(Player payer, ManaCost cost, out SourceChoice payment, ICard? exclude = null) =>
        TryAutoSelectSources(payer, cost, out payment, exclude, spend: null);

    /// <summary>
    /// <see cref="TryAutoSelectSources(Player, ManaCost, out SourceChoice, ICard?)"/>
    /// for a spend context (an activated ability's cost, CR 106.4): mana the
    /// context may not spend, floating or from a source, does not count.
    /// </summary>
    internal bool TryAutoSelectSources(Player payer, ManaCost cost, out SourceChoice payment, ICard? exclude, ManaSpendContext? spend) =>
        AutoSelect(payer, cost, out payment, exclude, spend, alsoAllow: null);

    /// <summary>
    /// Auto-pay for an answer that names no source (CR 601.2g-h): the
    /// selection <see cref="TryAutoSelectSources(Player, ManaCost, out SourceChoice, ICard?, ManaSpendContext?)"/>
    /// makes, keeping the Phyrexian pips the player chose to pay with life
    /// (<see cref="SourceChoice.PhyrexianLife"/>, CR 107.4f): the sources are
    /// chosen for the rest of the cost. False when that life cannot be paid
    /// (CR 119.4) or the sources cannot pay the rest.
    /// </summary>
    internal bool TryAutoSelectSources(Player payer, ManaCost cost, SourceChoice answer, out SourceChoice payment, ICard? exclude,
        ManaSpendContext? spend, SearchLimitStatus? limit = null)
    {
        ArgumentNullException.ThrowIfNull(answer);
        if (answer.PhyrexianLife is not { } life || cost.PhyrexianPips.Count == 0)
            return AutoSelect(payer, cost, out payment, exclude, spend, alsoAllow: null, keepCreatures: true, searchStatus: limit);
        payment = SourceChoice.Empty;
        if (!PhyrexianLifeSplits(payer, cost, answer).Any()) return false;
        if (!AutoSelect(payer, cost.PayPhyrexian(life), out var plain, exclude, spend, alsoAllow: null, reservedLife: life.Count * 2,
                keepCreatures: true, searchStatus: limit)) return false;
        payment = plain with { PhyrexianLife = life };
        return true;
    }

    /// <summary>
    /// The selection <see cref="TryAutoSelectSources(Player, ManaCost, out SourceChoice, ICard?, ManaSpendContext?)"/>
    /// makes, but also using abilities with a sacrifice or discard cost that
    /// <paramref name="alsoAllow"/> accepts. Not auto-pay: an agent that calls
    /// this names the sources it returns (a bot choosing to spend a Treasure).
    /// </summary>
    internal bool TrySelectSourcesAllowing(Player payer, ManaCost cost, Func<IManaAbility, bool> alsoAllow, out SourceChoice payment,
        ICard? exclude = null, ManaSpendContext? spend = null, SearchLimitStatus? limit = null)
    {
        ArgumentNullException.ThrowIfNull(alsoAllow);
        return AutoSelect(payer, cost, out payment, exclude, spend, alsoAllow, searchStatus: limit);
    }

    private bool AutoSelect(Player payer, ManaCost cost, out SourceChoice payment, ICard? exclude, ManaSpendContext? spend,
        Func<IManaAbility, bool>? alsoAllow, int reservedLife = 0, bool sourcesOnly = false, bool keepCreatures = false, SearchLimitStatus? searchStatus = null)
    {
        if (payer == null) throw new ArgumentNullException(nameof(payer));
        if (cost == null) throw new ArgumentNullException(nameof(cost));

        payment = SourceChoice.Empty;

        // CR 107.4f — a Phyrexian pip is paid with its colour or 2 life.
        // Auto-pay pays with mana when the sources can and with life otherwise
        // (PhyrexianLifeSplits, fewest life first), and the payment it returns
        // records that choice so Pay pays exactly it. A hybrid pip (CR 107.4e)
        // is paid too: each plain resolution is tried and the fewest sources win.
        if (cost.PhyrexianPips.Count > 0)
        {
            var stopped = false;
            foreach (var split in PhyrexianLifeSplits(payer, cost, SourceChoice.Empty))
            {
                if (searchStatus is not null) searchStatus.Reached = false;
                if (AutoSelect(payer, cost.PayPhyrexian(split), out var plainPayment, exclude, spend, alsoAllow, split.Count * 2, sourcesOnly, keepCreatures, searchStatus))
                {
                    payment = plainPayment with { PhyrexianLife = split };
                    return true;
                }
                stopped |= searchStatus?.Reached == true;
            }
            if (searchStatus is not null) searchStatus.Reached = stopped;
            return false;
        }

        cost = cost.ForPaymentBy(payer);
        var pool = payer.ManaPool;

        // Candidate untapped mana sources the player controls.
        var candidates = new List<(ICard Card, IReadOnlyList<IManaAbility> Abilities)>();
        var keepForLast = new List<(ICard Card, IReadOnlyList<IManaAbility> Abilities)>();
        foreach (var card in Payments.Payment.ManaSources(payer))
        {
            // An ability that taps or sacrifices its own source cannot also
            // tap that source for mana (CR 602.2b, 605.3a).
            if (ReferenceEquals(card, exclude)) continue;

            // CR 601.2g / 605.3a — auto-pay never chooses an ability whose
            // cost sacrifices or discards (a Treasure, Phyrexian Tower's
            // creature): which permanent or card to give up is the player's
            // choice, made by naming the source. The cast or activation is
            // still offered when only such a source can pay.
            // #4023 — nor one that costs the player's last life (CR 119.4):
            // paying it is theirs to choose, by naming the source.
            var all = Payments.Payment.AbilitiesOf(card, _layers);
            bool Allowed(IManaAbility a) => (spend is null || !spend.Value.Withholds(a))
                && ((!a.CostSacrificesOrDiscards && !CostsLastLife(a, payer)) || alsoAllow?.Invoke(a) == true);
            var abilities = all.Where(a => Allowed(a) && CouldActivateInSequence(a, payer))
                .SelectMany(a => ProjectedManaAbility.For(a, spend, includeFeeders: true, demand: cost.MaximumManaPayment)).ToList();
            if (abilities.Count == 0) continue;

            // A source that also has such an ability (Phyrexian Tower's
            // {B}{B}) is used last, so tapping it does not take that choice
            // away when another source can pay.
            (all.Any(a => a.CostSacrificesOrDiscards) ? keepForLast : candidates).Add((card, abilities));
        }
        candidates.AddRange(keepForLast);

        // #4075 — auto-pay never pays a declared cost (life, damage, mana,
        // anything beyond tapping) when free abilities pay, and when they
        // cannot it uses as few sources with a cost as it can, the cheapest
        // first (CostRank). Pass 0 selects from the free abilities alone; pass
        // k adds every ability of the k cheapest sources that have a cost.
        // (It used to take the sources in battlefield order: Sunbaked Canyon's
        // life before a Mountain; and then any costed set: Ash Zealot's {R}{R}
        // with Canyon, Mana Confluence and a Mountain paid 2 life, not 1.)
        var searched = SearchStatesTotal;
        var steps = SelectWithStatus(null, searchStatus);
        if (steps == null) return false;
        if (keepCreatures && SearchStatesTotal - searched <= PreferenceStates) steps = KeepCreatures(payer, candidates, steps, spend, Select);
        payment = new SourceChoice(steps.Select(a => (ICard)a.Source).ToArray()) { Steps = steps };
        return true;

        // The selection over `candidates`: the cost tier (#4075), then the riders (#4384).
        List<IManaAbility>? Select(IReadOnlyList<(ICard Card, IReadOnlyList<IManaAbility> Abilities)>? only) =>
            SelectWithStatus(only, searchStatus?.Prompt is { } prompt ? new(prompt) : null);

        List<IManaAbility>? SelectWithStatus(IReadOnlyList<(ICard Card, IReadOnlyList<IManaAbility> Abilities)>? only,
            SearchLimitStatus? status)
        {
            var everyCandidate = candidates;
            if (only is not null) candidates = only.ToList();
            var (best, tier) = SelectByCostTier(status);
            var selected = best is null || reservedLife > 0 || NeedsOrderedSearch(candidates.Select(c => c.Abilities).ToList(), spend)
                ? best : PreferRiderSources(best, tier);
            candidates = everyCandidate;
            return selected;
        }

        // The cheapest tier of costs that pays (see above) and its selection.
        // Tier k + 1 has every option of tier k, so whether a tier pays rises
        // with k: the dearest tier answers no in one search, and halving finds
        // the cheapest one that pays (#5798). That asks the dearest tier first,
        // which only the compact search answers cheaply: with a source that is
        // searched in order or a filter (#5808), the tiers are tried cheapest
        // first, so a payment never searches sources it does not come to.
        (List<IManaAbility>? Chosen, int Tier) SelectByCostTier(SearchLimitStatus? status)
        {
            var everyCandidate = candidates;
            var free = everyCandidate.Select(c => (IReadOnlyList<IManaAbility>)c.Abilities.Where(CostsNothing).ToList()).ToArray();
            var costed = everyCandidate.Where((c, i) => c.Abilities.Count > free[i].Count)
                // Ranked by its cheapest COSTED ability: a source's free ability ({C}
                // from a painland or Talisman) is already in every pass, so it says
                // nothing about what adding the source costs.
                .OrderBy(c => c.Abilities.Where(a => !CostsNothing(a)).Min(CostRank)).ToList();
            List<IManaAbility>? best = null;
            var low = 0;
            var high = costed.Count;
            if (EveryTierIsCompact(everyCandidate.Select(c => c.Abilities).ToList(), spend))
            {
                best = Tier(high, status);
                if (best is null) low = high;
                while (low < high)
                {
                    var middle = (low + high) / 2;
                    if (Tier(middle, status) is { } found)
                    {
                        best = found;
                        high = middle;
                    }
                    else low = middle + 1;
                }
            }
            else
            {
                var limit = status ?? new SearchLimitStatus();
                while ((best = Tier(low, limit)) is null && !limit.Reached && low < high) low++;
                high = low;
            }
            candidates = everyCandidate;
            return (best, best is null ? int.MaxValue : high);

            List<IManaAbility>? Tier(int k, SearchLimitStatus? limit = null)
            {
                var added = costed.Take(k).Select(c => c.Card).ToHashSet(ReferenceEqualityComparer.Instance);
                candidates = everyCandidate
                    .Select((c, i) => (c.Card, Abilities: added.Contains(c.Card) ? c.Abilities : free[i]))
                    .Where(c => c.Abilities.Count > 0)
                    .OrderBy(c => added.Contains(c.Card) ? 1 : 0).ToList();
                return FindPayment(pool, candidates.Select(c => c.Abilities).ToList(), cost, spend, everySource: false,
                    keepLastLife: payer.NeverPaysLastLifeForMana || payer.AutoPayKeepsLastLife && alsoAllow is null, reservedLife: reservedLife,
                    sourcesOnly: sourcesOnly, limitStatus: limit);
            }
        }

        // #4384 — CR 106.6: use the sources whose mana affects this spell when
        // that takes no more sources and no dearer cost than the selection
        // already made. Each is committed to that mana, and the rest of the
        // cost is selected as if it were floating.
        List<IManaAbility> PreferRiderSources(List<IManaAbility> selection, int selectionTier)
        {
            var everyCandidate = candidates;
            var floating = pool;
            var committed = new List<IManaAbility>();
            var committedPool = floating;
            foreach (var source in everyCandidate)
            {
                foreach (var rider in source.Abilities.Where(a => GivesRider(a, spend)))
                {
                    candidates = everyCandidate
                        .Where(c => !ReferenceEquals(c.Card, source.Card) && !committed.Any(a => ReferenceEquals(a.Source, c.Card))).ToList();
                    pool = committedPool.Add(ProjectedManaAbility.UnitsOf(rider));
                    var (rest, restTier) = SelectByCostTier(searchStatus?.Prompt is { } prompt ? new(prompt) : null);
                    if (rest is null || restTier > selectionTier || committed.Count + 1 + rest.Count > selection.Count) continue;
                    committed.Add(rider);
                    committedPool = pool;
                    selection = committed.Concat(rest).ToList();
                    break;
                }
            }
            candidates = everyCandidate;
            pool = floating;
            return selection;
        }

    }

    /// <summary>
    /// Maximum number of previously visited states to retain. An uncached
    /// state may be visited again. It can never change the payment verdict.
    /// </summary>
    internal const int SearchStateBudget = 100_000;

    private static readonly AsyncLocal<int?> BudgetOverride = new();

    /// <summary>The budget in force on this flow (<see cref="SearchStateBudget"/>
    /// unless a test lowered it with <see cref="WithSearchBudget"/>).</summary>
    internal static int EffectiveSearchBudget => BudgetOverride.Value ?? SearchStateBudget;

    /// <summary>Tests only: lower the state budget on the current flow until disposed.</summary>
    internal static IDisposable WithSearchBudget(int budget)
    {
        var previous = BudgetOverride.Value;
        BudgetOverride.Value = budget;
        return new Restore(() => BudgetOverride.Value = previous);
    }

    private sealed class Restore(Action restore) : IDisposable
    {
        public void Dispose() => restore();
    }

    /// <summary>States the last search on this thread visited (for tests).</summary>
    [ThreadStatic]
    internal static int LastSearchStates;

    /// <summary>States every search on this thread visited since
    /// <see cref="ResetSearchStates"/>: one question may make several searches
    /// (tiers, hybrid halves, Phyrexian splits), which
    /// <see cref="LastSearchStates"/> cannot measure (for tests).</summary>
    [ThreadStatic]
    internal static long SearchStatesTotal;

    /// <summary>The part of <see cref="SearchStatesTotal"/> the ordered search
    /// (<see cref="FindOrderedPayment"/>) visited (for tests).</summary>
    [ThreadStatic]
    internal static long OrderedSearchStatesTotal;

    /// <summary>The part of <see cref="SearchStatesTotal"/> spent deciding the
    /// plain sources before the ordered search (#5808, for tests).</summary>
    [ThreadStatic]
    internal static long PlainPhaseStatesTotal;

    internal static void ResetSearchStates()
    {
        SearchStatesTotal = 0;
        OrderedSearchStatesTotal = 0;
        PlainPhaseStatesTotal = 0;
    }

    private static ManaCounts[][] Outputs(IReadOnlyList<IReadOnlyList<IManaAbility>> options) =>
        options.Select(o => o.Select(ProjectedManaAbility.CountsOf).ToArray()).ToArray();

    // CR 107.4b, 107.4c: a matching unit pays its typed pip first. Only
    // the surplus can pay generic. Equal remainders have equal continuations.
    // CR 107.4h: snow mana pays {S} before generic. One that paid a typed pip
    // is "held": other mana of that type, found later, takes the pip over and
    // frees it for {S}, so the order sources are tried in does not matter.
    private readonly record struct Remainder(ManaCounts Typed, int Generic, int Snow, ManaCounts Held)
    {
        public int Total => Typed.Total + Generic + Snow;

        public Remainder After(ManaCounts output)
        {
            if (Snow == 0)
            {
                var left = Typed.Remove(output);
                var surplus = output.Total - (Typed.Total - left.Total);
                return new(left, Math.Max(0, Generic - surplus), 0, ManaCounts.None);
            }

            var typed = Typed;
            var held = Held;
            int freed = 0, spare = 0;
            foreach (var type in ManaTypes)
            {
                var snow = output.Snow(type);
                var plain = output[type] - snow;
                var pip = Math.Min(plain, typed[type]);
                typed = typed.Without(type, pip);
                var taken = Math.Min(plain - pip, held[type]);
                held = held.Without(type, taken);
                freed += taken;
                spare += plain - pip - taken;
                var snowPip = Math.Min(snow, typed[type]);
                typed = typed.Without(type, snowPip);
                held = held.Plus(type, snowPip);
                freed += snow - snowPip;
            }
            var toSnow = Math.Min(freed, Snow);
            return new(typed, Math.Max(0, Generic - spare - (freed - toSnow)), Snow - toSnow,
                toSnow == Snow ? ManaCounts.None : held);
        }
    }

    private static readonly ManaColor[] ManaTypes =
    [
        ManaColor.Colorless, ManaColor.White, ManaColor.Blue, ManaColor.Black, ManaColor.Red, ManaColor.Green,
    ];

    private static ManaCounts MaxByType(ManaCounts a, ManaCounts b) => new(
        Math.Max(a.White, b.White), Math.Max(a.Blue, b.Blue), Math.Max(a.Black, b.Black),
        Math.Max(a.Red, b.Red), Math.Max(a.Green, b.Green), Math.Max(a.Colorless, b.Colorless));

    /// <summary>What one activation takes from the payer besides tapping its
    /// source (#5798): life paid, damage dealt to them, energy.</summary>
    internal readonly record struct ResourceCost(int Life, int Damage, int Energy);

    /// <summary>The life and energy the activations of one payment may take in
    /// all; <see cref="CountsDamage"/> when damage counts against the life, and
    /// <see cref="KeepsLastLife"/> when that of a trigger that waits does too.</summary>
    internal readonly record struct ResourceBudget(int Life, int Energy, bool CountsDamage, bool KeepsLastLife = false);

    // Depth-first branch and bound. The remaining sources' total and per-type
    // maxima rule out impossible prefixes. The largest single output bounds
    // the fewest further sources needed. Only the memo is budgeted: a miss
    // always explores a real option and a success retains its exact witnesses.
    // With costs (parallel to outputs), an option is taken only within the life
    // and energy left, and among the fewest sources the least life and damage,
    // then the least energy, win (#5798). A state also carries what is left of
    // each, no more than the later sources could still take, so a surplus
    // does not split states. Both are packed (the two slacks beside the index,
    // the score in one number), so a search without costs carries no more.
    internal static int[]? SearchPayment(ManaCounts[][] outputs, ManaCounts pool, ManaCost cost,
        bool everySource = false, int required = -1, ResourceCost[][]? costs = null, ResourceBudget funds = default,
        SearchLimitStatus? status = null)
    {
        LastSearchStates = 0;
        var remaining = new Remainder(new ManaCounts(cost.White, cost.Blue, cost.Black, cost.Red, cost.Green, cost.Colorless),
            cost.PlainGeneric, cost.Snow, ManaCounts.None).After(pool);
        var count = outputs.Length;
        var capacity = new (ManaCounts Types, int Total, int Largest, int Snow, int Life, int Energy)[count + 1];
        for (var i = count - 1; i >= 0; i--)
        {
            if ((everySource || i == required) && outputs[i].Length == 0) return null;
            var types = ManaCounts.None;
            var largest = 0;
            var snow = 0;
            var life = 0;
            var energy = 0;
            for (var o = 0; o < outputs[i].Length; o++)
            {
                var output = outputs[i][o];
                types = MaxByType(types, output);
                largest = Math.Max(largest, output.Total);
                snow = Math.Max(snow, output.SnowTotal);
                if (costs is null) continue;
                life = Math.Max(life, costs[i][o].Life + (funds.CountsDamage ? costs[i][o].Damage : 0));
                energy = Math.Max(energy, costs[i][o].Energy);
            }
            var suffix = capacity[i + 1];
            capacity[i] = (types.Add(suffix.Types), largest + suffix.Total, Math.Max(largest, suffix.Largest),
                snow + suffix.Snow, life + suffix.Life, energy + suffix.Energy);
        }

        int[]? best = null;
        var bestScore = long.MaxValue;
        var path = new int[count];
        var memo = new Dictionary<(int Layer, Remainder Left), long>();
        var budget = EffectiveSearchBudget;
        var prompt = status?.Prompt;
        var stateLimit = prompt?.Remaining ?? int.MaxValue;
        var stopped = false;
        Visit(0, remaining, 0, funds.Life, funds.Energy, 0, 0);
        prompt?.Spend(LastSearchStates);
        if (stopped)
        {
            prompt!.Record(new("state budget", LastSearchStates, 0));
            if (best is null) status!.Reached = true;
        }
        return best;

        void Visit(int index, Remainder left, int used, int lifeLeft, int energyLeft, int life, int energy)
        {
            if (stopped) return;
            // A source that must be used still has its price to pay.
            if (left.Total == 0 && (costs is null || (everySource ? index == count : required < index)))
            {
                var score = Score(everySource ? count : used + (required >= index ? 1 : 0), life, energy);
                if (score >= bestScore) return;
                bestScore = score;
                best = (int[])path.Clone();
                Array.Fill(best, everySource ? 0 : -1, index, count - index);
                if (required >= index) best[required] = 0;
                return;
            }
            var (types, total, largest, snow, lifeAhead, energyAhead) = capacity[index];
            if (left.Total > total || !left.Typed.Remove(types).IsEmpty || left.Snow > snow + left.Held.Total) return;
            int minimum = left.Total == 0 ? used : used + 1 + (left.Total - 1) / largest;
            // Nothing below this state beats what it starts from.
            var floor = Score(everySource ? count : minimum, life, energy);
            if (floor >= bestScore) return;

            var slack = Math.Min(lifeLeft, lifeAhead) + (funds.Life + 1) * Math.Min(energyLeft, energyAhead);
            var key = (index + count * slack, left);
            var reached = Score(used, life, energy);
            if (memo.TryGetValue(key, out var earlier) && earlier <= reached) return;
            if (LastSearchStates == stateLimit)
            {
                stopped = true;
                return;
            }
            if (memo.Count < budget) memo[key] = reached;
            LastSearchStates++;
            SearchStatesTotal++;

            var seen = new HashSet<(Remainder, int)>();
            for (var o = 0; o < outputs[index].Length; o++)
            {
                var price = costs is null ? default : costs[index][o];
                var taken = price.Life + (funds.CountsDamage ? price.Damage : 0);
                if (taken > lifeLeft || price.Energy > energyLeft) continue;
                var next = left.After(outputs[index][o]);
                if ((!everySource && index != required && next == left)
                    || !seen.Add((next, price.Life | price.Damage << 10 | price.Energy << 20))) continue;
                path[index] = o;
                Visit(index + 1, next, used + 1, lifeLeft - taken, energyLeft - price.Energy,
                    life + price.Life + price.Damage, energy + price.Energy);
                if (floor >= bestScore) return;
            }
            if (!everySource && index != required)
            {
                path[index] = -1;
                Visit(index + 1, left, used, lifeLeft, energyLeft, life, energy);
            }
        }

        // Sources used, then life paid or dealt, then energy: less is better.
        static long Score(int sources, int life, int energy) => (long)sources << 40 | (long)life << 20 | (uint)energy;
    }

    /// <summary>The payment context of this search's game, for a test that
    /// holds a search and pays with it.</summary>
    internal Majik.Core.Payments.PaymentContext Context(Player payer) => new(payer, _layers, _eventBus);

    /// <summary>
    /// Whether the engine would select sources that pay <paramref name="cost"/>
    /// together with the floating mana (<see cref="Majik.Core.Payments.Payment.Propose"/>
    /// makes the plan). Probes only.
    /// </summary>
    public bool CanAutoPay(Player payer, ManaCost cost, ICard? exclude = null, ManaSpendContext? spend = null) =>
        TryAutoSelectSources(payer, cost, out _, exclude, spend);

    /// <summary>
    /// Whether <paramref name="sources"/>, with the floating mana, pay
    /// <paramref name="cost"/> under <paramref name="spend"/>. Probes only.
    /// </summary>
    /// <param name="phyrexianLife">The colours of the Phyrexian symbols paid
    /// with life; null: any split the payer can pay (never the last life);
    /// empty: mana pays every one.</param>
    public bool SourcesPay(Player payer, ManaCost cost, IReadOnlyList<ICard> sources, ManaSpendContext? spend = null,
        IReadOnlyList<ManaColor>? phyrexianLife = null) =>
        CanProduceFor(payer, cost, new SourceChoice(sources) { PhyrexianLife = phyrexianLife }, spend);

    /// <summary>
    /// The sources the search selects for <paramref name="cost"/> when it may
    /// also use an ability with a sacrifice or discard cost that
    /// <paramref name="alsoAllow"/> accepts; null when none pay. Not the
    /// engine's proposal: an agent that calls this names the sources it
    /// returns (a bot choosing to spend a Treasure).
    /// </summary>
    public IReadOnlyList<ICard>? SelectSourcesAllowing(Player payer, ManaCost cost, Func<IManaAbility, bool> alsoAllow,
        ICard? exclude = null, ManaSpendContext? spend = null)
    {
        ArgumentNullException.ThrowIfNull(alsoAllow);
        return AutoSelect(payer, cost, out var selected, exclude, spend, alsoAllow, sourcesOnly: true, keepCreatures: true)
            ? selected.Sources : null;
    }

    /// <summary>
    /// CR 601.2g-h, 107.4f — the mana abilities that pay <paramref name="cost"/>
    /// from the sources <paramref name="choice"/> names, in the order they are
    /// activated, or null when those sources and the floating mana cannot pay
    /// it. Changes nothing: <see cref="Majik.Core.Payments.Payment"/> makes
    /// the plan from it and pays that.
    /// <para>Each Phyrexian symbol is paid with mana of its colour or 2 life:
    /// the split the choice names, or (left to the payment) the one with the
    /// least life these sources can pay (<see cref="PhyrexianLifeSplits"/>).
    /// Under <paramref name="spendAsAnyColor"/> (CR 609.4b) the coloured
    /// symbols take mana of any colour. Mana with a restriction that does not
    /// permit <paramref name="spend"/> pays nothing (CR 106.6), and an
    /// ability's own mana cost is paid from the mana made before it (#3949).</para>
    /// </summary>
    /// <param name="lifePips">The Phyrexian symbols paid with life.</param>
    /// <param name="match">The cost the mana is matched against: the life
    /// symbols gone, the coloured ones generic under the permission.</param>
    /// <exception cref="InvalidOperationException">A named source has no mana
    /// ability.</exception>
    internal List<IManaAbility>? PlanFor(Player payer, ManaCost cost, SourceChoice choice, ManaSpendContext spend,
        bool spendAsAnyColor, out IReadOnlyList<ManaColor> lifePips, out ManaCost match)
    {
        ArgumentNullException.ThrowIfNull(payer);
        ArgumentNullException.ThrowIfNull(cost);
        ArgumentNullException.ThrowIfNull(choice);
        lifePips = Array.Empty<ManaColor>();
        match = spendAsAnyColor ? cost.WithColoredFoldedToGeneric() : cost;
        if (choice.Steps is { } steps)
        {
            lifePips = choice.PhyrexianLife ?? [];
            var plain = cost.PayPhyrexian(lifePips);
            match = spendAsAnyColor ? plain.WithColoredFoldedToGeneric() : plain;
            match = match.ForPaymentBy(payer);
            return steps.ToList();
        }
        List<IManaAbility>? picked = null;
        if (cost.PhyrexianPips.Count > 0)
        {
            picked = PickAbilities(payer, match, choice, spend, out lifePips);
            if (picked is null) return null;
            var plain = cost.PayPhyrexian(lifePips);
            match = spendAsAnyColor ? plain.WithColoredFoldedToGeneric() : plain;
            choice = choice with { PhyrexianLife = null };
        }

        // CR 106.4 — each source's ability is picked under the spend: a
        // source with restricted and unrestricted abilities (Delighted
        // Halfling's {C} beside its legendary-only colours) pays a generic
        // symbol with the unrestricted one (#3673).
        match = match.ForPaymentBy(payer);
        var abilities = picked ?? PickAbilities(payer, match, choice, spend);
        if (abilities is null) return null;
        // CR 106.6: an activation can deposit units with different spend restrictions.
        if (Majik.Core.Payments.Payment.PoolAfter(payer, abilities) is not { } simulated
            || !simulated.CountsFor(spend).CanPay(match)) return null;
        return abilities;
    }
}
/// <summary>Reported (contained) when the payment search could not decide whether a card is affordable.</summary>
public sealed class PaymentSearchBudgetExceededException(string message) : Exception(message);
