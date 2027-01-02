using System.Numerics;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Targeting;

namespace Majik.Core.Game.Casting;

/// <summary>
/// CR 601.2c before 601.2f: the price of a cast for each choice of its targets, read from the same total as the actual
/// payment. The offer, the target prompt and the check of its answer all ask here, so they agree.
/// <para>What a total reads of the targets is which conditions some target meets and how many different targets there are
/// (<see cref="CostTargetPrice"/>). Targets that meet the same conditions are interchangeable, so one of each kind is tried
/// in each slot, and each distinct price is worked out once, however many candidates there are.</para>
/// </summary>
internal sealed class TargetPricedCost
{
    /// <summary>One "if it targets ..." on this cast. <paramref name="Weight"/> is its mana, below zero for a reduction.</summary>
    private readonly record struct PriceTest(CostTargetPrice Rule, ICard Source, Player Controller, int Weight);

    private readonly record struct Kind(BigInteger Meets, Player? Controller, bool Counted);

    private readonly CastProposal _proposal;
    private readonly GameContext _game;
    private readonly SpellFace? _face;
    private readonly Card _card;
    private readonly IReadOnlyList<TargetRequest?> _requests;
    private readonly Func<TotalCost> _read;
    private readonly Func<TotalCost, bool> _canPay;
    private readonly Dictionary<object, BigInteger> _meets = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<(BigInteger Meets, int Count), (TotalCost Total, bool Payable)> _prices = [];
    private readonly IReadOnlyList<object>?[] _pools;
    private List<PriceTest> _tests;
    // Each "for each target" price: its mana, and how many targets come free of it.
    private List<(int Beyond, int Weight)> _perTarget;

    private TargetPricedCost(CastProposal proposal, Card card, GameContext game, SpellFace? face,
        IReadOnlyList<TargetRequest?> requests, Func<TotalCost> read, Func<TotalCost, bool> canPay)
    {
        (_proposal, _card, _game, _face, _read, _canPay) = (proposal, card, game, face, read, canPay);
        _requests = (proposal.TargetCeilings ?? TargetCeilings.Bind(requests, game, Chooser)) is { } ceilings
            ? ceilings.Apply(requests) : requests;
        _pools = new IReadOnlyList<object>?[requests.Count];
        (_tests, _perTarget) = ([], []);
        ReadPrices();
    }

    private TargetChooser Chooser => new(_proposal.Caster, _card, SourceIsSpell: true, X: _proposal.X);

    private bool CanReduce => _perTarget.Exists(static each => each.Weight < 0) || _tests.Exists(static test => test.Weight < 0);

    /// <summary>The prices of this cast, or null when nothing on it reads its targets.</summary>
    internal static TargetPricedCost? For(CastProposal proposal, GameContext game, IReadOnlyList<TargetRequest?> requests,
        Func<TotalCost> read, Func<TotalCost, bool> canPay, SpellFace? face = null)
    {
        if (requests.Count == 0 || proposal.Card is not Card card || !AnyReadsTargets(card, proposal.Caster, game, face)) return null;
        return new(proposal, card, game, face, requests, read, canPay);
    }

    internal static TotalCost Cheapest(CastProposal proposal, CastDryContext context, Func<TotalCost> read)
    {
        var (requests, _) = ModalTargetLayout.ChosenRequirements(proposal.Definition.Modes.Count,
            proposal.Definition.TargetRequests, proposal.Modes);
        if (requests.Count == 0 || proposal.Card is not Card card
            || !AnyReadsTargets(card, proposal.Caster, context.Game, context.Face)) return read();
        if (TargetSeatLayout.Bind(requests, context.Game, proposal.Caster) is { } seats)
            requests = seats.Expand(requests);
        var prices = new TargetPricedCost(proposal, card, context.Game, context.Face, requests, read,
            total => ActivateManaAbilities.CanPay(proposal, context, total));
        // Whether there are enough targets is judged at 601.2c.
        return prices.Cheapest([])?.Total ?? read();
    }

    /// <summary>The cheapest total that can be paid once <paramref name="chosen"/> are the targets of the first slots, null
    /// when none can.</summary>
    internal int? PayableWith(IReadOnlyList<IReadOnlyList<object>> chosen) =>
        Cheapest(chosen) is { Payable: true } best ? best.Total.Mana.CheapestTotal : null;

    /// <summary>The candidates of the next slot that belong to a choice that can be paid, each with its cheapest total.</summary>
    internal Dictionary<object, int> Offered(IReadOnlyList<IReadOnlyList<object>> chosen, TargetRequest next,
        IReadOnlyList<object> live) => Offered(chosen, next, live, out _, findRequired: false);

    /// <summary>CR 601.2c, 601.2f: an optional slot needs targets only if the remaining slots cannot supply the discount.
    /// Keep a smallest payable set from the same search that prices each candidate.</summary>
    private Dictionary<object, int> Offered(IReadOnlyList<IReadOnlyList<object>> chosen, TargetRequest next,
        IReadOnlyList<object> live, out IReadOnlyList<object>? required, bool findRequired)
    {
        required = null;
        var needsDiscount = findRequired && next.MinTargets == 0 && next.MaxTargets > 0
            && CanReduce && !PayableWith([.. chosen, []]).HasValue;
        var offered = new Dictionary<object, int>(ReferenceEqualityComparer.Instance);
        foreach (var candidate in live)
            foreach (var set in Sets(candidate, chosen, live, Math.Max(1, next.MinTargets), Math.Min(next.MaxTargets, live.Count)))
            {
                if (PayableWith([.. chosen, set]) is not { } price) continue;
                if (!offered.TryGetValue(candidate, out var lowest) || price < lowest) offered[candidate] = price;
                if (needsDiscount && (required is null || set.Count < required.Count)
                    && ReferenceEquals(Decisions.ChooseTargets.TogetherLegal(set, next.Description, next.SameGraveyard), set))
                    required = set;
            }
        return offered;
    }

    /// <summary>CR 601.2c, 601.2f-h. Limit the prompt to payable choices, including the number of targets.
    /// Only a slot that must earn a discount needs a fallback for the bot.</summary>
    internal Dictionary<object, int> PricePrompt(IReadOnlyList<IReadOnlyList<object>> chosen, ref TargetRequest next,
        ref IReadOnlyList<object> live, int index, int count)
    {
        var offered = Offered(chosen, next, live, out var required, findRequired: true);
        if (offered.Count < live.Count) live = live.Where(offered.ContainsKey).ToList();
        if (required is not null) next = next with { MinTargets = required.Count };
        if (next.MaxTargets > 1 && Math.Max(Most(chosen, next, live), required?.Count ?? 0) is var most
            && most < Math.Min(next.MaxTargets, live.Count))
        {
            next = next with { MaxTargets = most };
            if (most == 0) live = [];
        }
        if (required is not null)
        {
            var prompt = next.WithCandidates(live) with { RequirementIndex = index, RequirementCount = count };
            next = next with { WithinPrice = WithDiscount(chosen, prompt, required) };
        }
        return offered;
    }

    /// <summary>How many targets the next slot can have at most for a total that can be paid.</summary>
    internal int Most(IReadOnlyList<IReadOnlyList<object>> chosen, TargetRequest next, IReadOnlyList<object> live)
    {
        var most = Math.Min(next.MaxTargets, live.Count);
        if (most == 0) return 0;
        var ranked = Ranked([], chosen, live, most, out var dearerFrom);
        // The targets that lower the total come first, so from here on it only grows.
        var least = Math.Max(1, next.MinTargets);
        var low = Math.Min(most, Math.Max(dearerFrom, least));
        if (!Pays(low))
        {
            // CR 118.7a: a generic reduction leaves the coloured mana of a further target, so fewer can still be payable.
            do low--;
            while (low >= least && !Pays(low));
            return low < least ? 0 : low;
        }
        while (low < most)
        {
            var middle = low + (most - low + 1) / 2;
            if (Pays(middle)) low = middle;
            else most = middle - 1;
        }
        return low;

        bool Pays(int count) => PayableWith([.. chosen, ranked.GetRange(0, count)]).HasValue;
    }

    /// <summary>As many of <paramref name="wanted"/>, the best first, as can be paid together.</summary>
    internal IReadOnlyList<object> Within(IReadOnlyList<IReadOnlyList<object>> chosen, TargetRequest next,
        IReadOnlyList<object> live, IReadOnlyList<object> wanted)
    {
        if (wanted.Count == 0 || PayableWith([.. chosen, wanted]).HasValue) return wanted;
        List<object> kept = [];
        foreach (var target in wanted)
        {
            kept.Add(target);
            if (!PayableWith([.. chosen, Completed(kept, chosen, next, live)]).HasValue) kept.RemoveAt(kept.Count - 1);
        }
        return Completed(kept, chosen, next, live);
    }

    /// <summary>CR 601.2c, 601.2f. When the bot needs a discount, keep its preferred targets if possible.
    /// A payable set on the side the effect wants takes precedence over the first set in board order.</summary>
    private Func<IReadOnlyList<object>, IReadOnlyList<object>> WithDiscount(
        IReadOnlyList<IReadOnlyList<object>> chosen, TargetRequest request, IReadOnlyList<object> required) => wanted =>
    {
        var polarity = TargetEffect.OfRequest(_game, _proposal.Caster, request).Polarity;
        bool Preferred(object target) => polarity == TargetPolarity.Unknown
            || TargetCollection.ControllerNamedBy(target) is not { } player
            || (player == _proposal.Caster) == (polarity == TargetPolarity.Beneficial);
        bool Pays(IReadOnlyList<object> picks) => picks.Count >= request.MinTargets && picks.Count <= request.MaxTargets
            && ReferenceEquals(Decisions.ChooseTargets.TogetherLegal(picks, request.Description, request.SameGraveyard), picks)
            && PayableWith([.. chosen, picks]).HasValue;

        if (wanted.All(Preferred) && Pays(wanted)) return wanted;
        var fallback = required;
        if (!required.All(Preferred))
        {
            var preferred = request.LegalCandidates.Where(Preferred).ToList();
            if (preferred.Count >= request.MinTargets)
            {
                var most = Math.Min(request.MaxTargets, preferred.Count);
                fallback = preferred.SelectMany(first => Sets(first, chosen, preferred, request.MinTargets, most))
                    .FirstOrDefault(Pays) ?? required;
            }
        }
        // Keep the discount while adding the best remaining picks, up to the prompt's limit.
        var kept = fallback.ToList();
        foreach (var target in wanted)
        {
            if (kept.Count == request.MaxTargets) break;
            if (!Preferred(target) || kept.Contains(target)) continue;
            kept.Add(target);
            if (!Pays(kept)) kept.RemoveAt(kept.Count - 1);
        }
        return kept;
    };

    /// <summary>A player or an object left while the targets were chosen.</summary>
    internal void Invalidate()
    {
        _meets.Clear();
        _prices.Clear();
        Array.Clear(_pools);
        ReadPrices();
    }

    /// <summary>Whether anything on this cast, its own text or a permanent's, prices its targets. It allocates nothing.</summary>
    internal static bool AnyReadsTargets(Card card, Player caster, GameContext game, SpellFace? face = null)
    {
        using var readFace = face is null ? null : card.ReadAsFace(face);
        var own = card.Abilities;
        for (var i = 0; i < own.Count; i++)
            if (own[i] is CostModifierAbility { Definition: { Lifetime: ModifierLifetime.ThisSpell, Targets: not null } }) return true;
        var players = game.AllPlayers;
        for (var seat = 0; seat < players.Count; seat++)
        {
            var board = players[seat].Zones.Battlefield.CardsView;
            for (var i = 0; i < board.Count; i++)
            {
                var abilities = board[i].Abilities;
                for (var j = 0; j < abilities.Count; j++)
                {
                    IReadOnlySet<ValueObjects.ManaColor>? colors = null;
                    if (abilities[j] is CostModifierAbility { Definition: { Lifetime: ModifierLifetime.Battlefield, Targets: not null } rule } modifier
                        && rule.Applies(new(card, caster, board[i], game.ActivePlayer, modifier.CopyEffect), ref colors)) return true;
                }
            }
        }
        return false;
    }

    private void ReadPrices()
    {
        (_tests, _perTarget) = ([], []);
        using var readFace = _face is null ? null : _card.ReadAsFace(_face);
        var caster = _proposal.Caster;
        foreach (var ability in _card.Abilities)
            if (ability is CostModifierAbility { Definition: { Lifetime: ModifierLifetime.ThisSpell, Targets: { } aims } own })
                Add(own, aims, _card, caster);
        foreach (var player in _game.AllPlayers)
            foreach (var source in player.Zones.Battlefield.CardsView)
                foreach (var ability in source.Abilities)
                {
                    IReadOnlySet<ValueObjects.ManaColor>? colors = null;
                    if (ability is CostModifierAbility { Definition: { Lifetime: ModifierLifetime.Battlefield, Targets: { } aims } rule } modifier
                        && rule.Applies(new(_card, caster, source, _game.ActivePlayer, modifier.CopyEffect), ref colors))
                        Add(rule, aims, source, source.Controller ?? caster);
                }

        void Add(CostModifierDef rule, CostTargetPrice aims, ICard source, Player controller)
        {
            var weight = rule.Generic + rule.Pips.Total;
            if (rule.Operation == CostOperation.Reduce) weight = -weight;
            if (aims.Beyond is { } beyond) _perTarget.Add((beyond, weight));
            else _tests.Add(new(aims, source, controller, weight));
        }
    }

    private (TotalCost Total, bool Payable)? Cheapest(IReadOnlyList<IReadOnlyList<object>> chosen)
    {
        var slots = new IReadOnlyList<object>[_requests.Count];
        for (var i = 0; i < chosen.Count; i++) slots[i] = chosen[i];
        (TotalCost Total, bool Payable)? best = null;
        Visit(chosen.Count);
        return best;

        void Visit(int slot)
        {
            if (slot < slots.Length)
            {
                foreach (var option in Options(slot, slots))
                {
                    slots[slot] = option;
                    Visit(slot + 1);
                }
                return;
            }
            var price = PriceOf(slots);
            if (best is not { } known || price.Payable && !known.Payable
                || price.Payable == known.Payable && price.Total.Mana.CheapestTotal < known.Total.Mana.CheapestTotal) best = price;
        }
    }

    // The choices of one slot that can differ in price, given those of the slots before it.
    private IEnumerable<IReadOnlyList<object>> Options(int slot, IReadOnlyList<object>[] slots)
    {
        if (_requests[slot] is not { MaxTargets: > 0 } request)
        {
            yield return [];
            yield break;
        }
        if (request.MinTargets == 0)
        {
            yield return [];
            if (!CanReduce) yield break;
        }
        var before = new ArraySegment<IReadOnlyList<object>>(slots, 0, slot);
        var permitted = Permitted(slot, slots);
        var least = Math.Max(1, request.MinTargets);
        var groups = request.SameGraveyard && request.MaxTargets > 1
            ? TargetCandidateService.ByGraveyard(permitted).Select(static group => (IReadOnlyList<object>)group.Cast<object>().ToList())
            : [permitted];
        foreach (var group in groups)
        {
            var most = Math.Min(request.MaxTargets, group.Count);
            if (most < least) continue;
            foreach (var first in OneOfEachKind(slot, group, before))
                foreach (var set in Sets(first, before, group, least, most)) yield return set;
        }
    }

    // The sets with this target that can differ in price: more targets than asked for are worth trying while they can lower it.
    private IEnumerable<IReadOnlyList<object>> Sets(object first, IReadOnlyList<IReadOnlyList<object>> before,
        IReadOnlyList<object> pool, int least, int most)
    {
        // From here on each target costs the same again.
        var level = _perTarget.Count == 0 ? 0 : _perTarget.Max(static each => each.Beyond);
        var size = PerTarget(level + 1) < 0 ? most
            : Math.Min(most, least + level + _tests.Count(static test => test.Weight < 0));
        if (size == 1) return [[first]];
        var picks = Ranked([first], before, pool, size, out _);
        return Enumerable.Range(least, Math.Max(0, picks.Count - least + 1)).Select(count => picks.GetRange(0, count));
    }

    private List<object> Permitted(int slot, IReadOnlyList<object>[] slots)
    {
        var request = _requests[slot]!;
        var pool = _pools[slot] ??= Pool(request);
        IEnumerable<object> permitted = pool;
        if (request.DistinctFromRequest is { } other) permitted = permitted.Where(target => !slots[other].Contains(target));
        if (request.ControlledByRequest is { } by)
            permitted = permitted.Where(target => slots[by].Any(pick =>
                ReferenceEquals(TargetCollection.ControllerNamedBy(pick), TargetCollection.ControllerNamedBy(target))));
        return [.. permitted];
    }

    private IReadOnlyList<object> Pool(TargetRequest request)
    {
        var live = TargetEvaluator.Candidates(request.Spec, _game, Chooser);
        // CR 601.2c: "any other target" with no pool of its own.
        return live.Count == 0 && request is { ReadsItsPhrase: true, DistinctFromRequest: { } earlier } && _requests[earlier] is { } other
            ? TargetEvaluator.Candidates(request.Spec with { Filter = other.Spec.Filter }, _game, Chooser) : live;
    }

    private IEnumerable<object> OneOfEachKind(int slot, IReadOnlyList<object> pool, IReadOnlyList<IReadOnlyList<object>> before)
    {
        // A later slot that can't share a target, or that names this one's controller, tells more of them apart.
        var spare = 1;
        var byController = false;
        for (var later = slot + 1; later < _requests.Count; later++)
        {
            if (_requests[later]?.DistinctFromRequest == slot) spare += Math.Max(1, _requests[later]!.MinTargets);
            byController |= _requests[later]?.ControlledByRequest == slot;
        }
        return pool.GroupBy(target => new Kind(Meets(target), byController ? TargetCollection.ControllerNamedBy(target) : null,
                _perTarget.Count > 0 && before.Any(picks => picks.Contains(target))))
            .SelectMany(kind => kind.Take(spare));
    }

    // The picks, then the targets that make the total lowest one by one.
    private List<object> Ranked(IReadOnlyList<object> picks, IReadOnlyList<IReadOnlyList<object>> before,
        IReadOnlyList<object> pool, int count, out int dearerFrom)
    {
        List<object> ranked = [.. picks];
        dearerFrom = ranked.Count;
        var number = CostTargetPrice.Different([.. before, picks]);
        var met = before.Append(picks).SelectMany(static slot => slot).Aggregate(BigInteger.Zero, (all, target) => all | Meets(target));
        var kinds = pool.Where(target => !picks.Contains(target)).GroupBy(Meets)
            .Select(static kind => (Meets: kind.Key, Targets: new Queue<object>(kind))).ToList();
        while (ranked.Count < count && kinds.Count > 0)
        {
            var next = kinds.MinBy(kind => Weight(kind.Meets & ~met));
            var change = Weight(next.Meets & ~met) + PerTarget(++number);
            ranked.Add(next.Targets.Dequeue());
            met |= next.Meets;
            if (change <= 0) dearerFrom = ranked.Count;
            if (next.Targets.Count == 0) kinds.Remove(next);
        }
        return ranked;
    }

    private IReadOnlyList<object> Completed(IReadOnlyList<object> picks, IReadOnlyList<IReadOnlyList<object>> chosen,
        TargetRequest request, IReadOnlyList<object> live) =>
        picks.Count >= request.MinTargets ? [.. picks] : Ranked(picks, chosen, live, request.MinTargets, out _);

    private BigInteger Meets(object target)
    {
        if (_meets.TryGetValue(target, out var meets)) return meets;
        for (var i = 0; i < _tests.Count; i++)
            if (_tests[i].Rule.Matches(target, _tests[i].Source, _tests[i].Controller)) meets |= BigInteger.One << i;
        return _meets[target] = meets;
    }

    private int Weight(BigInteger meets)
    {
        var weight = 0;
        for (var i = 0; i < _tests.Count && !meets.IsZero; i++, meets >>= 1)
            if (!meets.IsEven) weight += _tests[i].Weight;
        return weight;
    }

    // What the target with this number adds by being one more.
    private int PerTarget(int number) => _perTarget.Sum(each => number > each.Beyond ? each.Weight : 0);

    private (TotalCost Total, bool Payable) PriceOf(IReadOnlyList<IReadOnlyList<object>> slots)
    {
        var met = slots.SelectMany(static slot => slot).Aggregate(BigInteger.Zero, (all, target) => all | Meets(target));
        var key = (met, _perTarget.Count == 0 ? 0 : CostTargetPrice.Different(slots));
        if (!_prices.TryGetValue(key, out var price)) _prices.Add(key, price = Read());
        return price;

        (TotalCost, bool) Read()
        {
            var total = Quote(_card, slots, _read);
            return (total, _canPay(total));
        }
    }

    private static TotalCost Quote(Card card, IReadOnlyList<IReadOnlyList<object>> targets, Func<TotalCost> read)
    {
        var before = card.PendingCastTargets;
        card.SetPendingCastTargets(targets);
        try
        {
            return read();
        }
        finally
        {
            if (before is null) card.ClearPendingCastTargets();
            else card.SetPendingCastTargets(before);
        }
    }
}
