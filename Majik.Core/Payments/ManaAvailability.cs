using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Mana;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.Payments;

public enum ManaAffordability
{
    Impossible,
    Payable,
    Stopped,
}

/// <summary>
/// CR 601.2g, 605.3a — the mana a player could make now: each untapped
/// permanent with the mana abilities they could activate. The one answer to
/// "can this mana be paid", for the offer (a dry run), the stages and
/// <see cref="Payment.IsPayable"/>. Read once and asked about many costs: a
/// priority's offer prices a whole hand against one board.
/// </summary>
internal class ManaAvailability
{
    // An optional sequence uses a finite announced count. This
    // ceiling is for X hints and bot choices when a repeatable source can
    // replenish its own activation price. Fixed costs still use their demand.
    private const int RepeatableManaXCeiling = 256;
    private readonly Player _payer;
    private readonly PaymentContext _context;
    private readonly Func<IManaAbility, bool>? _abilities;
    private List<Source>? _sources;
    private Dictionary<ICard, IReadOnlyList<IManaAbility>>? _raw;
    private bool _retainRaw;
    private Dictionary<ICard, Source>? _byCard;
    private ManaCounts[][]? _unrestrictedTaps;

    /// <param name="context">Who pays, and what they pay with.</param>
    /// <param name="abilities">Which mana abilities count; null: every one
    /// that could be activated. A bot's choice of what to tap asks about the
    /// abilities that take no other object first (#5985).</param>
    public ManaAvailability(PaymentContext context, Func<IManaAbility, bool>? abilities = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        _context = context;
        _payer = context.Payer;
        _abilities = abilities;
    }

    /// <summary>The available abilities of a source, with its outputs cached for this offer.</summary>
    private sealed record Source(ICard Card, IReadOnlyList<IManaAbility> Abilities)
    {
        private IReadOnlyList<IManaAbility>? _outputs;

        internal IReadOnlyList<IManaAbility> Outputs(int demand) =>
            Card.Controller?.Game?.Services.Triggers.HasManaAdded == true
                ? Abilities.SelectMany(a => ProjectedManaAbility.For(a, null, demand: demand)).ToArray()
                : _outputs ??= Abilities.SelectMany(a => ProjectedManaAbility.For(a, null)).ToArray();

        /// <summary>CR 106.4 — this source with only the abilities whose mana
        /// <paramref name="spend"/> may spend; null when none is left.</summary>
        public Source? For(ManaSpendContext spend, int demand)
        {
            // This snapshot prices all spells at one priority. The firings
            // belong to the board, while spending restrictions belong to a cost.
            var permitted = Outputs(demand).Where(a => !spend.Withholds(a)).Select(a => ProjectedManaAbility.ForSpend(a, spend)).ToList();
            return permitted.Count == 0 ? null : new Source(Card, permitted);
        }
    }

    /// <summary>Keep the payer and ability filter for a different board view, without sharing cached sources.</summary>
    internal virtual ManaAvailability ReadAgain() => new(_context, _abilities);

    internal virtual ManaPool Pool => _payer.ManaPool;

    // Only a dry run may see the pool and unused sources after an earlier, projected payment (CR 601.2g-h).
    internal sealed class Forecast(PaymentContext context, ManaPool pool, Func<IManaAbility, bool> available)
        : ManaAvailability(context, available)
    {
        internal override ManaPool Pool => pool;
        internal override ManaAvailability ReadAgain() => new Forecast(_context, pool, _abilities!);
    }

    internal void Invalidate()
    {
        _sources = null;
        _raw?.Clear();
        _byCard = null;
        _unrestrictedTaps = null;
    }

    /// <summary>The mana abilities of <paramref name="card"/> that count
    /// here (none: it is no source).</summary>
    internal IReadOnlyList<IManaAbility> AbilitiesOf(ICard card)
    {
        _byCard ??= Sources.ToDictionary(s => s.Card, ReferenceEqualityComparer.Instance as IEqualityComparer<ICard>);
        return _byCard.TryGetValue(card, out var source) ? source.Abilities : [];
    }

    /// <summary>Every mana ability that counts here, with the mana each can make.</summary>
    internal IEnumerable<(ICard Card, IReadOnlyList<IManaAbility> Abilities)> Abilities =>
        Sources.Select(s => (s.Card, s.Abilities));

    /// <summary>What <paramref name="card"/> can make with each of its
    /// abilities that count here, one entry for each way an ability can be
    /// activated (a choice of colour is one entry for each colour).</summary>
    internal IEnumerable<ManaCounts> OutputsOf(ICard card)
    {
        _byCard ??= Sources.ToDictionary(s => s.Card, ReferenceEqualityComparer.Instance as IEqualityComparer<ICard>);
        return _byCard.TryGetValue(card, out var source)
            ? source.Outputs(1).Select(ProjectedManaAbility.CountsOf) : [];
    }

    internal void RetainRawAbilities() => _retainRaw = true;

    private IReadOnlyList<IManaAbility> RawAbilities(ICard card)
    {
        if (_raw is null) return Payment.AbilitiesOf(card, _context.Layers);
        if (!_raw.TryGetValue(card, out var abilities))
            _raw.Add(card, abilities = Payment.AbilitiesOf(card, _context.Layers));
        return abilities;
    }

    // CR 605.3a: a priority action must be possible now. Payment can first
    // activate a feeder, so its projected and sequenced options stay separate.
    internal bool HasImmediateAbility(ICard card)
    {
        try
        {
            foreach (var ability in RawAbilities(card))
                if (AllowsImmediately(card, ability)) return true;
            return false;
        }
        catch (Exception ex)
        {
            EngineDiagnostics.ReportOnce(card, "ManaAvailability:priority source", ex,
                $"The mana abilities of '{card.Name}' could not be read");
            return false;
        }
    }

    internal IReadOnlyList<IManaAbility> ImmediateAbilities(ICard card)
    {
        var raw = RawAbilities(card);
        List<IManaAbility>? filtered = null;
        for (var i = 0; i < raw.Count; i++)
        {
            var ability = raw[i];
            if (AllowsImmediately(card, ability))
            {
                filtered?.Add(ability);
            }
            else if (filtered is null)
            {
                filtered = new(i);
                for (var j = 0; j < i; j++) filtered.Add(raw[j]);
            }
        }
        return filtered ?? raw;
    }

    internal bool AllowsImmediately(ICard card, IManaAbility ability)
    {
        try { return Services.ManaAbilityActivator.Allows(ability, _payer); }
        catch (Exception ex)
        {
            EngineDiagnostics.ReportOnce(card, "ManaAvailability:priority", ex,
                $"A mana ability of '{card.Name}' threw while checking activation");
            return false;
        }
    }

    private List<Source> Sources => _sources ??= Read();

    private List<Source> Read()
    {
        if (_retainRaw) _raw ??= new(ReferenceEqualityComparer.Instance);
        var list = new List<Source>();
        foreach (var card in Payment.ManaSources(_payer))
        {
            try
            {
                var abilities = RawAbilities(card)
                    .Where(a => ManaPaymentResolver.CouldActivateInSequence(a, _payer))
                    // #4115 — a bot does not count a source it would not activate.
                    .Where(a => !_payer.DeclinesToActivate(a))
                    .Where(a => _abilities is null || _abilities(a))
                    .ToList();
                if (abilities.Count > 0) list.Add(new Source(card, abilities));
            }
            // A card-supplied gate that throws leaves that source out, not the answer.
            catch (Exception ex)
            {
                EngineDiagnostics.ReportOnce(card, "ManaAvailability:source", ex,
                    $"The mana abilities of '{card.Name}' threw; it is not counted as a mana source");
            }
        }
        return list;
    }

    /// <summary>A colour-blind upper bound on mana for sizing X. The
    /// exact X still requires a legal ordered payment for its total cost.</summary>
    public int Potential
    {
        get
        {
            var available = Sources.Select(SourcePotential).ToArray();
            var finite = Pool.Total + available.Sum(a => a.Finite);
            return (int)Math.Min(int.MaxValue,
                available.Any(a => a.CanReplenishItself) ? Math.Max(finite, RepeatableManaXCeiling) : finite);
        }
    }

    private (long Finite, bool CanReplenishItself) SourcePotential(Source source)
    {
        var oneShot = source.Abilities.Where(a => !ManaPaymentState.MayRepeat(a)).ToList();
        var ordinary = oneShot.Where(a => a.TapsAsCost || a.CostSacrificesOnlyItsSource)
            .Select(Output).DefaultIfEmpty(0).Max();
        var tapping = oneShot.Where(a => a.TapsAsCost && !a.CostSacrificesOnlyItsSource && !ManaPaymentState.IsOpaque(a))
            .Select(Output).DefaultIfEmpty(0).Max();
        var taplessSacrifice = oneShot.Where(a => !a.TapsAsCost && a.CostSacrificesOnlyItsSource)
            .Select(Output).DefaultIfEmpty(0).Max();
        ordinary = Math.Max(ordinary, tapping + taplessSacrifice);
        var limited = oneShot.Where(a => !a.TapsAsCost && !a.CostSacrificesOnlyItsSource)
            .GroupBy(a => (ManaPaymentState.BaseAbility(a) as ManaAbility)?.OnceEachTurnLine)
            .Sum(group => group.Max(Output));
        var repeatable = source.Abilities.Where(ManaPaymentState.MayRepeat)
            .Select(a => (Cost: a.ExtraCost, Output: Output(a), Capacity: Capacity(a))).ToArray();
        var repeated = repeatable.GroupBy(a => a.Cost)
            .Sum(group => group.Max(a => (long)a.Output * (a.Capacity ?? 0)));
        return (ordinary + (long)limited + repeated, repeatable.Any(a => a.Output > 0 && a.Capacity is null));

        static int Output(IManaAbility ability) =>
            Math.Max(0, TriggeredMana.MaximumTotal(ability) - (ability.ExtraCost?.Mana?.CheapestTotal ?? 0));

        int? Capacity(IManaAbility ability)
        {
            var limits = new List<int>();
            var cost = ability.ExtraCost;
            if (cost is { Life: > 0, DamageToController: 0 })
                limits.Add(Math.Max(0, _payer.LifeTotal - (_payer.NeverPaysLastLifeForMana ? 1 : 0)) / cost.Life);
            if (cost is { Energy: > 0 }) limits.Add(_payer.EnergyCounters / cost.Energy);
            if (cost?.RemovedCounter is { } type && source.Card is Permanent permanent) limits.Add(permanent.Counters.Count(type));
            if (ManaPaymentState.SacrificeOf(ability) is { SacrificeCount: > 0 } sacrifice)
                limits.Add(sacrifice.EligiblePermanents(_payer).Count / sacrifice.SacrificeCount);
            if (cost?.Component is ITapChoiceCost tap)
                limits.Add(tap.EligibleToTap(_payer).Count / Math.Max(1, tap.Requirement.Count));
            if (cost?.Component is IChooseCardToDiscardCost discard) limits.Add(discard.EligibleDiscards(_payer).Count);
            if (cost?.Component is IChooseCardsCost { CardCount: > 0 } cards)
                limits.Add(cards.EligibleCards(_payer).Count / cards.CardCount);
            return limits.Count == 0 ? null : limits.Min();
        }
    }

    /// <summary>
    /// CR 601.2g-h — whether <paramref name="cost"/> can be paid under
    /// <paramref name="spend"/> from the floating pool and the sources, less
    /// <paramref name="excludedSource"/> and the
    /// context's excluded permanent. Coloured and {C} symbols are matched by
    /// the bounded search the payment uses, so a dual land is not spent on the
    /// wrong colour; a Phyrexian symbol is its colour or 2 life (CR 107.4f).
    /// </summary>
    public ManaAffordability CanPayWithAnySource(ManaCost cost, ManaSpendContext spend, object? subject = null,
        ICard? excludedSource = null, ManaPaymentResolver.SearchLimitStatus? limit = null,
        ManaCounts projectedMana = default)
    {
        ArgumentNullException.ThrowIfNull(cost);
        cost = cost.ForPaymentBy(_payer);
        var pool = Pool.CountsFor(spend).Add(projectedMana);
        if (spend.ObjectCosts is not null) spend = spend.ReadEligibility(_payer);
        if (spend.HasReservations && !ManaPaymentState.Start(_payer).CanFinish(spend)) return ManaAffordability.Impossible;
        if (cost.PhyrexianPips.Count == 0 && pool.CanPay(cost)) return ManaAffordability.Payable;
        // Across a hand, unrestricted independent taps have the same outputs for
        // every spell. A witness from that subset is sufficient; a miss still
        // uses the complete ordered search, including filters and reserved objects.
        if (cost.PhyrexianPips.Count == 0 && !spend.HasTapChoices && excludedSource == null && _context.Exclude == null && spend is { Tapped: null, Taken: null, Attacking: null }
            && _payer.Game?.Services.Triggers.HasManaAdded != true)
        {
            _unrestrictedTaps ??= Sources.Select(s => s.Outputs(1)
                .Where(a => a.TapsAsCost && !a.HasAdditionalCost && !a.CostSacrificesOrDiscards
                    && !ManaPaymentState.NeedsTracking(a) && ProjectedManaAbility.IsUnrestricted(a)
                    && !(_payer.NeverPaysLastLifeForMana && ManaAbilityCosts.TapDamage(a) > 0))
                .Select(ProjectedManaAbility.CountsOf).Distinct().ToArray())
                .Where(group => group.Length != 0).ToArray();
            if (cost.HybridResolutions().Any(plain =>
                    ManaPaymentResolver.SearchPayment(_unrestrictedTaps, pool, plain, status: limit) != null))
                return ManaAffordability.Payable;
        }
        var sources = Sources
            .Where(s => !ReferenceEquals(s.Card, _context.Exclude) && !ReferenceEquals(s.Card, excludedSource))
            .Select(s => s.For(spend, cost.MaximumManaPayment)).OfType<Source>().ToList();
        var options = sources.Select(s => s.Abilities).ToList();
        if (!options.Any(g => ManaPaymentState.CanUseMoreThanOnce(g) || g.Any(ManaPaymentState.CanShowMoreLater)))
        {
            var capacity = pool.Total + sources.Sum(s => s.Abilities.Max(a => a.ManaGenerated.TotalValue));
            if (capacity < cost.CheapestTotal - cost.PhyrexianPips.Count) return ManaAffordability.Impossible;
            // CR 609.4b: with False Dawn, white mana can pay a symbol of any color.
            if ((spend.HasTapChoices || spend.Tapped is not null) && !cost.HasSpendColors
                && MissingRequiredType(cost, pool, options))
                return ManaAffordability.Impossible;
        }

        if (cost.PhyrexianPips.Count != 0)
            return SearchPhyrexian(cost, spend, pool, options, limit);

        var payable = Search(cost, spend, options, 0, new(0, 1), out var stop, limit);
        return Answer(cost, payable, stop, limit);
    }

    // CR 601.2g-h: even reserving every eligible tap for mana cannot supply
    // a missing required type. Count all alternative outputs independently,
    // an upper bound; only the ordered search can accept a payment.
    private static bool MissingRequiredType(ManaCost cost, ManaCounts pool,
        IReadOnlyList<IReadOnlyList<IManaAbility>> sources)
    {
        var (white, blue, black, red, green, colorless, snow) =
            (cost.White - pool.White, cost.Blue - pool.Blue, cost.Black - pool.Black,
                cost.Red - pool.Red, cost.Green - pool.Green, cost.Colorless - pool.Colorless, cost.Snow - pool.SnowTotal);
        if (Enough()) return false;
        foreach (var abilities in sources)
        {
            foreach (var ability in abilities)
            {
                var output = ProjectedManaAbility.CountsOf(ability);
                white -= output.White;
                blue -= output.Blue;
                black -= output.Black;
                red -= output.Red;
                green -= output.Green;
                colorless -= output.Colorless;
                snow -= output.SnowTotal;
            }
            if (Enough()) return false;
        }
        return true;

        bool Enough() => white <= 0 && blue <= 0 && black <= 0 && red <= 0 && green <= 0 && colorless <= 0 && snow <= 0;
    }

    private ManaAffordability SearchPhyrexian(ManaCost cost, ManaSpendContext spend, ManaCounts pool,
        IReadOnlyList<IReadOnlyList<IManaAbility>> options, ManaPaymentResolver.SearchLimitStatus? limit)
    {
        // CR 107.4f, 119.4: reserve life before spending any on mana abilities.
        // A cutoff cannot spend the share reserved for another split.
        var start = ManaPaymentState.Start(_payer);
        var splits = cost.PhyrexianSplits().Where(split => split.Count == 0
            || start.CanFinish(spend, 2 * split.Count, _payer.NeverPaysLastLifeForMana))
            .Select(split => (Match: cost.PayPhyrexian(split), Life: 2 * split.Count)).ToArray();
        if (splits.Any(split => pool.CanPay(split.Match))) return ManaAffordability.Payable;

        ManaPaymentResolver.OrderedSearchStop interrupted = default;
        for (var i = 0; i < splits.Length; i++)
        {
            var (match, life) = splits[i];
            var payable = Search(match, spend, options, life, new(i, splits.Length), out var stop, limit);
            if (stop.Reached)
                interrupted = new(stop.Reason, interrupted.States + stop.States, interrupted.Work + stop.Work);
            if (payable) return Answer(cost, true, interrupted, limit);
        }
        return Answer(cost, false, interrupted, limit);
    }

    private bool Search(ManaCost match, ManaSpendContext spend, IReadOnlyList<IReadOnlyList<IManaAbility>> options,
        int life, ManaPaymentResolver.AvailabilityShare share, out ManaPaymentResolver.OrderedSearchStop stop,
        ManaPaymentResolver.SearchLimitStatus? limit) =>
        ManaPaymentResolver.FindPayment(Pool, options, match, spend, everySource: false, out stop,
            keepLastLife: _payer.NeverPaysLastLifeForMana, reservedLife: life, anyWitness: true,
            availabilityShare: share, limitStatus: limit) is not null;

    private ManaAffordability Answer(ManaCost cost, bool payable, ManaPaymentResolver.OrderedSearchStop stop,
        ManaPaymentResolver.SearchLimitStatus? limit)
    {
        if (stop.Reached && limit?.Prompt is null) ManaPaymentResolver.ReportOrderedLimit(_payer, cost, stop, payable);
        if (payable) return ManaAffordability.Payable;
        var stopped = stop.Reached || limit?.Reached == true;
        StoppedAtSearchLimit |= stopped;
        return stopped ? ManaAffordability.Stopped : ManaAffordability.Impossible;
    }

    internal bool StoppedAtSearchLimit { get; private set; }

    internal bool PaysByHand => _payer.Game?.Services.Decisions.KindOf(_payer) == Decisions.SeatKind.Remote;

    internal bool CanProceed(ManaAffordability result) =>
        result == ManaAffordability.Payable || result == ManaAffordability.Stopped && PaysByHand;

    internal bool CanPayOrAnnounceManually(ManaCost cost, ManaSpendContext spend) =>
        CanProceed(CanPayWithAnySource(cost, spend));
}
