using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.Costs;

/// <summary>
/// CR 601.2g, 107.4f — the prompt's list of the sources a payment with filters
/// can use: for each, is there a set of sources with it that
/// <see cref="ProblemWith"/> accepts? A "yes" is quick to find, but a "no"
/// searched for visits every way to feed every filter, so the list answers "no"
/// with a proof where the board is fixed (<see cref="IsFixedBoard"/>), and
/// searches only for what is left.
/// </summary>
public sealed partial class ManaPaymentResolver
{
    /// <summary>The most states one source's question searches. A source left
    /// undecided is listed if it may help; naming it has its own budget.</summary>
    internal int ListQuestionStates { get; init; } = 2_000;

    // A question over one known payment and the source it asks about answers "yes" in a few states or is not worth more.
    private const int FewSourcesStates = 250;

    /// <summary>Sources this resolver's lists left undecided at
    /// <see cref="ListQuestionStates"/> (for tests).</summary>
    internal int ListQuestionsCut { get; private set; }

    private List<ManaSourceOption> CostedSources(Player payer, ManaCost cost, ManaSpendContext? spend,
        IReadOnlyList<ICard> cards, IReadOnlyList<IReadOnlyList<IManaAbility>> options,
        IReadOnlyList<IReadOnlyList<IManaAbility>> helpful, ManaCounts pool, PromptSearchBudget budget,
        IReadOnlyList<IManaAbility>? zeroLifeWitness, bool anySourcePays, out bool searchLimitReached)
    {
        searchLimitReached = false;
        var limit = new SearchLimitStatus(budget);
        var listed = new ManaSourceOption?[cards.Count];
        var unverified = new ManaSourceOption?[cards.Count];
        // CR 107.4f — a split the floating mana pays needs no source.
        var splits = cost.PhyrexianSplits()
            .Where(split => Rules.LifePayment.CanPay(payer, split.Count * 2) && !pool.CanPay(cost.PayPhyrexian(split)))
            .ToList();
        if (splits.Count == 0) return [];

        var reads = OpeningReadProof(options);
        var fixedBoard = IsFixedBoard(cost, spend, options, reads);
        var proof = fixedBoard ? new UsefulSourceProof(cards, options, spend) : null;
        // On a settled board the answer of one source is that of its equals, unless another cost can take it.
        var settled = IsSettledBoard(cost, spend, options, reads);
        var chosen = settled ? ChosenByCosts(payer, options) : null;
        settled &= chosen is not null;
        var tokensShare = fixedBoard || IsFixedBoard(cost, spend, options, reads, allowRepeatable: true);
        var canShareAnswers = tokensShare || settled;
        var restrictions = canShareAnswers ? RestrictionsOf(options.SelectMany(group => group), payer.ManaPool) : [];
        var riders = new List<ManaRider>();
        var signatures = new string?[cards.Count];
        if (canShareAnswers)
        {
            for (var i = 0; i < cards.Count; i++)
            {
                if (spend?.Tapped?.Contains(cards[i]) == true || spend?.Taken?.Contains(cards[i]) == true) continue;
                if (chosen?.Contains(cards[i]) != true
                    && options[i].All(a => IsGroupable(a, reads, a.CostSacrificesOnlyItsSource && tokensShare)))
                    signatures[i] = Signature(new SourceGroup(cards[i], options[i], 0, false), restrictions, riders);
            }
        }

        foreach (var split in splits)
        {
            var mana = cost.PayPhyrexian(split);
            var life = split.Count * 2;
            var ways = WaysWithMana(mana);
            var answered = new Dictionary<string, ManaSourceOption?>(StringComparer.Ordinal);
            // Each source of a payment helps it, so an output that cannot help
            // is in none: a Treasure's other colors are not searched.
            var useful = proof is not null ? Useful(ways) : settled || reads?.HasClosedConditions == true
                ? options.Select(group => (IReadOnlyList<IManaAbility>)group.Where(a => reads?.Condition(a) is not false
                    && (!settled || ManaPaymentState.HasVariableOutput(a) || ways.Any(way => Helps(way, pool, ProjectedManaAbility.CountsOf(a))))).ToArray()).ToArray()
                : options;
            // What helps at once, alone: no filter, so finding these pay is quick.
            var atOnce = proof is null ? [] : useful.Select(group =>
                (IReadOnlyList<IManaAbility>)group.Where(a => HelpsAtOnce(a, ways, pool)).ToArray()).ToArray();
            List<IManaAbility>? found = life == 0 && zeroLifeWitness is not null
                && zeroLifeWitness.All(a => HelpsAtOnce(a, ways, pool)) ? zeroLifeWitness.ToList() : null;
            bool? payable = found is not null || anySourcePays && cost.PhyrexianPips.Count == 0 ? true : null;
            var payabilityStopped = false;
            bool? directWitness = found is null ? null : true;
            bool[]? filters = null;
            var genericFeederCount = 0;
            // Whether anything pays this split, asked only when it matters.
            bool Payable()
            {
                if (payable is { } known) return known;
                limit.Reached = false;
                var immediate = atOnce.Where(group => group.Count != 0).ToArray();
                found = Pays(immediate);
                if (found is null && (immediate.Length != useful.Count
                    || atOnce.Where((group, i) => group.Count != useful[i].Count).Any()))
                {
                    limit.Reached = false;
                    found = Pays(useful);
                }
                payabilityStopped = found is null && limit.Reached;
                return (payable = found is not null).Value;
            }

            List<IManaAbility>? Pays(IReadOnlyList<IReadOnlyList<IManaAbility>> from) => from.All(group => group.Count == 0) ? null
                : FindPayment(payer.ManaPool, from, mana, spend, everySource: false, manual: false,
                    reservedLife: life, anyWitness: true, limitStatus: limit);

            void Keep(int i, ManaSourceOption? option)
            {
                listed[i] = option;
                if (signatures[i] is { } signature) answered.TryAdd(signature, option);
            }

            // The questions over few sources come first, so that none waits behind a source that takes the whole budget.
            for (var pass = 0; pass < 2; pass++)
            for (var i = 0; i < cards.Count; i++)
            {
                if (listed[i] is not null || useful[i].Count == 0) continue;
                if (proof is not null)
                {
                    // CR 601.2g — a source whose mana helps at once joins any
                    // payment of the split: what it replaces is left floating.
                    if (atOnce[i].Count != 0 && Payable())
                    {
                        Keep(i, SourceOptionOf(cards[i], helpful[i].Count == 0 ? [atOnce[i][0]] : helpful[i]));
                        continue;
                    }
                }
                if (signatures[i] is { } same && answered.TryGetValue(same, out var twin))
                {
                    listed[i] = twin is null ? null : twin with { Source = cards[i] };
                    continue;
                }
                // Nothing pays this split: no source is part of a payment for
                // it, and asking about each would search as long as this does.
                if (!Payable())
                {
                    if (payabilityStopped) unverified[i] ??= SourceOptionOf(cards[i], useful[i]);
                    continue;
                }
                if (found is { } payment && (directWitness ??= payment.All(a => HelpsAtOnce(a, ways, pool))) == true
                    && payment.Any(a => ReferenceEquals(a.Source, cards[i])))
                {
                    Keep(i, SourceOptionOf(cards[i], Helping(i, payment)));
                    continue;
                }
                if (budget.Remaining == 0)
                {
                    budget.Record(new("state budget", 0, 0));
                    unverified[i] ??= SourceOptionOf(cards[i], useful[i]);
                    continue;
                }
                var witness = pass == 0 ? AmongFew(i) : null;
                if (witness is null)
                {
                    if (pass == 0) continue;
                    witness = Asked(useful, i, limit);
                    if (witness is null && fixedBoard && LastSearchStates >= ListQuestionStates) ListQuestionsCut++;
                }
                if (witness is null)
                {
                    if (limit.Reached) unverified[i] ??= SourceOptionOf(cards[i], useful[i]);
                    else Keep(i, null);
                    continue;
                }
                // The manual witness checked that each activation can contribute (CR 601.2g).
                for (var at = 0; at < cards.Count; at++)
                    if (listed[at] is null && witness.Exists(a => ReferenceEquals(a.Source, cards[at])))
                        Keep(at, SourceOptionOf(cards[at], Helping(at, witness)));
            }

            List<IManaAbility>? Asked(IReadOnlyList<IReadOnlyList<IManaAbility>> from, int source, SearchLimitStatus status)
            {
                status.Reached = false;
                LastSearchStates = 0;
                return FindPayment(payer.ManaPool, from, mana, spend, everySource: false, required: source,
                    manual: true, reservedLife: life, stateLimit: fixedBoard ? ListQuestionStates : int.MaxValue, limitStatus: status);
            }

            // CR 601.2g. A witness from a subset also pays on the full board.
            // A spare feeder lets a filter spend two units without taking
            // mana that the known payment uses for its colored symbols.
            List<IManaAbility>? AmongFew(int source)
            {
                if (filters is null)
                {
                    filters = useful.Select(group => group.Any(a => a.ExtraCost?.Mana is not null)).ToArray();
                    if (settled) found ??= Pays(useful);
                    if (filters.Count(filtered => filtered) == 1)
                        genericFeederCount = useful[Array.IndexOf(filters, true)]
                            .Where(a => a.CostSacrificesOnlyItsSource && a.ExtraCost?.Mana is not null)
                            .Select(a => a.ExtraCost!.Mana!.ForPaymentBy(a.Controller))
                            .Where(price => price.PlainGeneric == price.MaximumManaPayment)
                            .Select(price => price.PlainGeneric).DefaultIfEmpty().Max();
                }
                if (found is null || !fixedBoard && !settled && (directWitness != true || !filters.Contains(true))) return null;
                var few = Enumerable.Range(0, cards.Count).Where(at => at == source || filters[at]
                    || found.Any(a => ReferenceEquals(a.Source, cards[at]))).ToList();
                if (!fixedBoard && !settled && Enumerable.Range(0, cards.Count)
                        .FirstOrDefault(at => !few.Contains(at)
                            && useful[at].Any(a => CostsOnlyItself(a) && !HelpsAtOnce(a, ways, pool)), -1) is >= 0 and var feeder)
                {
                    few.Add(feeder);
                    few.Sort();
                }
                if (few.Count == cards.Count) return null;
                // Only a "yes" counts, so a stop here leaves the source to its own question.
                var part = budget.Part(fixedBoard ? ListQuestionStates : FewSourcesStates);
                var witness = AskFew();
                if (witness is null && genericFeederCount > 2 && part.Remaining > 0)
                {
                    // CR 601.2g. One large generic price may take several taps
                    // beyond the known payment. Try unrestricted feeders that
                    // leave its colored mana available for the final cost.
                    var extra = Enumerable.Range(0, cards.Count).Where(at => !few.Contains(at)
                        && useful[at].Any(a => a.TapsAsCost && CostsNothing(a)
                            && ProjectedManaAbility.UnitsOf(a).Any(u => u.Restriction is null)))
                        .OrderBy(at => useful[at].Any(a => HelpsAtOnce(a, ways, pool)))
                        .Take(genericFeederCount).ToArray();
                    if (extra.Length != 0 && few.Count + extra.Length < cards.Count)
                    {
                        few.AddRange(extra);
                        few.Sort();
                        witness = AskFew();
                    }
                }
                budget.Spend(part.Used);
                return witness;

                List<IManaAbility>? AskFew() =>
                    Asked(few.Select(at => useful[at]).ToArray(), few.IndexOf(source), new(part));
            }

            IReadOnlyList<IManaAbility> Helping(int i, List<IManaAbility> witness) =>
                helpful[i].Count == 0 ? [witness.First(a => ReferenceEquals(a.Source, cards[i]))] : helpful[i];
        }
        for (var i = 0; i < cards.Count; i++)
        {
            if (listed[i] is not null || unverified[i] is null) continue;
            listed[i] = unverified[i];
            searchLimitReached = true;
        }
        return listed.OfType<ManaSourceOption>().ToList();

        // CR 602.5b: omit abilities with a condition proved to stay false.
        IReadOnlyList<IReadOnlyList<IManaAbility>> Useful(IReadOnlyList<ManaCost> ways)
        {
            var alike = new Dictionary<string, bool[]>(StringComparer.Ordinal);
            return options.Select((group, i) =>
            {
                if (signatures[i] is not { } signature || !alike.TryGetValue(signature, out var helps))
                {
                    helps = group.Select(a => reads?.Condition(a) is not false && !proof!.CannotHelp(i, ways, pool, a)).ToArray();
                    if (signatures[i] is { } first) alike.Add(first, helps);
                }
                return (IReadOnlyList<IManaAbility>)group.Where((_, at) => helps[at]).ToArray();
            }).ToArray();
        }
    }

    // Makes mana one of the ways lacks, for nothing but itself.
    private static bool HelpsAtOnce(IManaAbility ability, IReadOnlyList<ManaCost> ways, ManaCounts floating)
    {
        if (!CostsOnlyItself(ability)) return false;
        var output = ProjectedManaAbility.CountsOf(ability);
        return !output.IsEmpty && ways.Any(way => Helps(way, floating, output));
    }

    /// <summary>A tap, or the source's own sacrifice, and nothing else.</summary>
    private static bool CostsOnlyItself(IManaAbility ability) =>
        (ability.CostSacrificesOnlyItsSource || ability.TapsAsCost && !ability.CostSacrificesOrDiscards)
        && ability.ExtraCost is null or { Mana: null, Life: 0, DamageToController: 0, Energy: 0 }
        && !ManaPaymentState.HasTriggeredDamage(ability);

    /// <summary>
    /// Whether no activation can change what another makes or may be: every
    /// ability shows all it can make, no condition can be turned on, and each
    /// costs only a tap, its own sacrifice, mana, life, damage or energy. Each
    /// source is used once, and nothing else is chosen with the payment.
    /// </summary>
    private static bool IsFixedBoard(ManaCost cost, ManaSpendContext? spend,
        IReadOnlyList<IReadOnlyList<IManaAbility>> options, OpeningReads? reads, bool allowRepeatable = false)
    {
        if (spend is { ObjectCosts: not null } or { HasTapChoices: true } or { SpendsAsAnyColor: true }
            || cost.Snow > 0 || cost.HasSpendColors
            || HasRepeatedSources(options) || !allowRepeatable && options.Any(ManaPaymentState.CanUseMoreThanOnce))
            return false;
        foreach (var ability in options.SelectMany(group => group))
        {
            if (ManaPaymentState.HasVariableOutput(ability)
                && (reads?.FixedOutput(ability) != true || ProjectedManaAbility.UnitsOf(ability).Count == 0))
                return false;
            if (ManaPaymentState.BaseAbility(ability) is ManaAbility { ReadsPaymentState: true }
                && reads?.Varies(ability) != false)
                return false;
            if (ManaPaymentState.IsOpaque(ability) || ManaPaymentState.HasOpaqueRead(ability)
                || ability.CostSacrificesOrDiscards && !ability.CostSacrificesOnlyItsSource
                || ability.ExtraCost is { Component: not null } or { PlacedCounter: not null }
                    or { RemovedCounter: not null } or { SacrificesWhenEmpty: true })
                return false;
            if (ability.ExtraCost?.Mana is { } price)
            {
                var paid = price.ForPaymentBy(ability.Controller);
                if (paid.Snow > 0 || paid.HasSpendColors
                    || ManaSpendContext.ForAbilityCost(ability.Source as ICard).SpendsAsAnyColor)
                    return false;
            }
        }
        return true;
    }

    /// <summary>
    /// Whether nothing an activation costs can change what another makes or may be, and no mana pays for more mana.
    /// Unlike <see cref="IsFixedBoard"/>, a cost may choose what it sacrifices or taps, and may be paid again. An
    /// ability that makes nothing the cost lacks is then in no payment, as in the search (CR 601.2g).
    /// </summary>
    private static bool IsSettledBoard(ManaCost cost, ManaSpendContext? spend,
        IReadOnlyList<IReadOnlyList<IManaAbility>> options, OpeningReads? reads) =>
        !NoGrouping && spend is not ({ ObjectCosts: not null } or { HasTapChoices: true } or { SpendsAsAnyColor: true })
        && cost.Snow == 0 && !cost.HasSpendColors && !HasRepeatedSources(options)
        && reads?.MaterialChoicesVary != true
        && options.All(group => group.All(a => a.ExtraCost?.Mana is null
            && !ManaPaymentState.IsOpaque(a) && !ManaPaymentState.HasOpaqueRead(a)
            && (ManaPaymentState.BaseAbility(a) is not ManaAbility { ReadsPaymentState: true } || reads?.Varies(a) == false)));

    // What the costs of the mana abilities themselves can sacrifice or tap; null when one does not say.
    private static HashSet<ICard>? ChosenByCosts(Player payer, IReadOnlyList<IReadOnlyList<IManaAbility>> options)
    {
        var chosen = new HashSet<ICard>(ReferenceEqualityComparer.Instance);
        foreach (var ability in options.SelectMany(group => group))
        {
            if (MayRemoveAnyPermanent(ability)) return null;
            if (ManaPaymentState.SacrificeOf(ability) is { } sacrifice) chosen.UnionWith(sacrifice.EligiblePermanents(payer));
            else if (ability.ExtraCost?.Component is ITapChoiceCost tap) chosen.UnionWith(tap.EligibleToTap(payer));
            else if (ability.ExtraCost?.Component is not null) return null;
        }
        return chosen;
    }

    /// <summary>
    /// Whether a proof shows that no payment of <paramref name="cost"/> uses
    /// every source of <paramref name="options"/>: each split the player can
    /// pay has one that helps nothing. Spares <see cref="ProblemWith"/> a
    /// search through every way to feed the filters.
    /// </summary>
    internal bool OneCannotHelp(Player payer, ManaCost cost, IReadOnlyList<ICard> cards,
        IReadOnlyList<IReadOnlyList<IManaAbility>> options, ManaSpendContext? spend, ManaCounts floating)
    {
        if (!options.Any(group => group.Any(a => a.ExtraCost?.Mana != null))
            || !IsFixedBoard(cost, spend, options, OpeningReadProof(options)))
            return false;
        var proof = new UsefulSourceProof(cards, options, spend);
        return cost.PhyrexianSplits().Where(split => Rules.LifePayment.CanPay(payer, split.Count * 2))
            .All(split =>
            {
                var ways = WaysWithMana(cost.PayPhyrexian(split));
                return Enumerable.Range(0, cards.Count).Any(i => proof.CannotHelp(i, ways, floating));
            });
    }

    /// <summary>
    /// A proof that a source can help no payment: every chain its mana can take
    /// ends in mana the cost does not lack. It ignores life, energy and whether
    /// the rest of the cost can be paid, so it errs only towards "may help".
    /// <para>In an accepted payment with the source, follow its mana to the
    /// activation that helps the cost. Each filter on the way gives up a unit of
    /// its price to that chain, so the last has one less to spend floating mana
    /// on. Every other filter used makes mana the cost lacks or pays for another
    /// used filter. So the floating mana the payment spends on filters is at
    /// most <c>B</c> below, and what helps after it also helps after
    /// <c>B</c>.</para>
    /// </summary>
    private sealed class UsefulSourceProof
    {
        private readonly record struct Filter(ManaSpendContext Spend, int Price, ManaCounts Takes);

        private readonly ManaColor[] _types =
            [ManaColor.White, ManaColor.Blue, ManaColor.Black, ManaColor.Red, ManaColor.Green, ManaColor.Colorless];

        private readonly Dictionary<int, Filter> _filters = [];
        private readonly ManaUnit[][] _units;
        private readonly ManaCounts[][] _outputs;
        private readonly Dictionary<int, ManaCounts[]> _filtered = [];
        private readonly Dictionary<int, ManaUnit[]> _filteredUnits = [];

        internal UsefulSourceProof(IReadOnlyList<ICard> cards, IReadOnlyList<IReadOnlyList<IManaAbility>> options,
            ManaSpendContext? spend)
        {
            _units = options.Select(group => group.SelectMany(ProjectedManaAbility.UnitsOf)
                .Where(u => u.Color != ManaColor.Generic).ToArray()).ToArray();
            _outputs = options.Select(group => group.Select(ProjectedManaAbility.CountsOf).ToArray()).ToArray();
            for (var i = 0; i < cards.Count; i++)
            {
                var priced = options[i].Where(a => a.ExtraCost?.Mana is { IsZero: false }).ToArray();
                if (priced.Length == 0) continue;
                var ways = priced.SelectMany(a => a.ExtraCost!.Mana!.ForPaymentBy(a.Controller).HybridResolutions()).ToArray();
                int Takes(ManaColor type) => ways.Max(way => Pips(way, type) + way.PlainGeneric);
                _filters.Add(i, new Filter(ManaSpendContext.ForAbilityCost(cards[i]), ways.Max(way => way.CheapestTotal),
                    new ManaCounts(Takes(ManaColor.White), Takes(ManaColor.Blue), Takes(ManaColor.Black),
                        Takes(ManaColor.Red), Takes(ManaColor.Green), Takes(ManaColor.Colorless))));
                _filtered[i] = priced.Select(ProjectedManaAbility.CountsOf).ToArray();
                _filteredUnits[i] = priced.SelectMany(ProjectedManaAbility.UnitsOf).ToArray();
            }
        }

        private static int Pips(ManaCost way, ManaColor type) => type switch
        {
            ManaColor.White => way.White,
            ManaColor.Blue => way.Blue,
            ManaColor.Black => way.Black,
            ManaColor.Red => way.Red,
            ManaColor.Green => way.Green,
            _ => way.Colorless,
        };

        // Some of this mana can pay part of that filter's price.
        private bool Feeds(IEnumerable<ManaUnit> units, int filter) =>
            units.Any(u => _filters[filter].Takes[u.Color] > 0 && u.CanSpendOn(_filters[filter].Spend));

        /// <summary>Whether no payment of one of <paramref name="ways"/> with
        /// <paramref name="floating"/> mana can use source <paramref name="source"/>,
        /// or can use it for <paramref name="only"/> when that is given.</summary>
        internal bool CannotHelp(int source, IReadOnlyList<ManaCost> ways, ManaCounts floating, IManaAbility? only = null)
        {
            var outputs = only is null ? _outputs[source] : [ProjectedManaAbility.CountsOf(only)];
            var reached = new HashSet<int>();
            var next = new Queue<IEnumerable<ManaUnit>>([only is null ? _units[source]
                : ProjectedManaAbility.UnitsOf(only).Where(u => u.Color != ManaColor.Generic)]);
            while (next.TryDequeue(out var units))
            {
                foreach (var filter in _filters.Keys)
                {
                    if (filter != source && !reached.Contains(filter) && Feeds(units, filter))
                    {
                        reached.Add(filter);
                        next.Enqueue(_filteredUnits[filter]);
                    }
                }
            }
            foreach (var way in ways)
            {
                if (MayHelp(outputs, last: -1, source, reached, way, floating)) return false;
                foreach (var filter in reached)
                    if (MayHelp(_filtered[filter], filter, source, reached, way, floating)) return false;
            }
            return true;
        }

        private bool MayHelp(ManaCounts[] outputs, int last, int source, HashSet<int> reached, ManaCost way, ManaCounts floating)
        {
            var kept = new HashSet<int>();
            if (_filters.ContainsKey(source)) kept.Add(source);
            if (last >= 0)
            {
                kept.Add(last);
                kept.UnionWith(reached.Where(filter => _filters[filter].Price >= 2));
            }
            var spenders = _filters.Keys.ToHashSet();
            while (true)
            {
                var (byType, most) = Spent(spenders, last);
                var next = new HashSet<int>(kept);
                next.UnionWith(spenders.Where(f => _filtered[f].Any(output => Needed(output, way, floating, byType, most))));
                var frontier = new Queue<int>(next);
                while (frontier.TryDequeue(out var paid))
                {
                    foreach (var payer in spenders)
                    {
                        if (payer != paid && !next.Contains(payer) && Feeds(_units[payer], paid))
                        {
                            next.Add(payer);
                            frontier.Enqueue(payer);
                        }
                    }
                }
                if (next.SetEquals(spenders))
                    return outputs.Any(output => Needed(output, way, floating, byType, most));
                spenders = next;
            }
        }

        // The most floating mana of each type, and in all, those filters can
        // take. The last filter of the chain has one unit less to give.
        private (ManaCounts ByType, int Most) Spent(HashSet<int> filters, int last)
        {
            Span<int> byType = stackalloc int[6];
            var most = 0;
            foreach (var index in filters)
            {
                var filter = _filters[index];
                var price = filter.Price - (index == last ? 1 : 0);
                most += price;
                for (var t = 0; t < _types.Length; t++) byType[t] += Math.Min(filter.Takes[_types[t]], price);
            }
            return (new ManaCounts(byType[0], byType[1], byType[2], byType[3], byType[4], byType[5]), most);
        }

        // Whether output is mana the cost still lacks once the filters have
        // taken what they can of the floating mana.
        private bool Needed(ManaCounts output, ManaCost way, ManaCounts floating, ManaCounts spent, int most)
        {
            if (output.IsEmpty) return false;
            int surplus = 0, taken = 0;
            foreach (var type in _types)
            {
                var pips = Pips(way, type);
                if (output[type] > 0 && Math.Max(0, floating[type] - spent[type]) < pips) return true;
                var spare = Math.Max(0, floating[type] - pips);
                surplus += spare;
                taken += Math.Min(spare, spent[type]);
            }
            return way.PlainGeneric > 0 && way.PlainGeneric - surplus + Math.Min(most, taken) > 0;
        }
    }
}
