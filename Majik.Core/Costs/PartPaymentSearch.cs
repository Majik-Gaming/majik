using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.Costs;

/// <summary>
/// CR 601.2g-h, 702.51a, 702.66a, 702.126a — the one search for what pays part
/// of a spell's total cost: is there a set of objects (creatures tapped for
/// convoke, cards exiled for delve, artifacts tapped for improvise), each of
/// which pays for one mana of what is left, such that the mana the caster can
/// still make pays the rest with those objects set aside? And which set should
/// a bot use? The offer and the bot's answer ask this and nothing else.
///
/// <para>The objects are not listed as subsets. Those that are interchangeable
/// for this payment are one group (<see cref="KeyOf"/>), and the search chooses
/// how many of each group pay, always the first members in the order a bot
/// gives them up: which of two interchangeable objects pays cannot change what
/// can be paid. Mana is asked about through the one resolver
/// (<c>canPay</c>), never decided here: a part payment is not mana, so it can
/// pay no Signet's {1}, no {C} symbol and no colour spent as though it were
/// another.</para>
///
/// <para>At each step the question is asked first in a form that cannot say
/// no wrongly: every object already chosen is set aside, and the members of the
/// groups still open both pay a part and stay available for mana
/// (<see cref="Relaxed"/>). If even that cannot be paid the branch is cut. At
/// the end the groups are all decided and the question is exact. The answer
/// never depends on a budget: nothing here turns "too many" into "no".</para>
/// </summary>
internal sealed class PartPaymentSearch
{
    /// <summary>A keyword that pays part of the total, with the objects it
    /// could pay with now (never one that another cost of the cast already
    /// uses).</summary>
    /// <param name="MostCards">The most of them that may pay together, or null
    /// for no limit (escape keeps cards back, CR 702.138a).</param>
    internal sealed record Kind(TotalCostPaymentKind Keyword, IReadOnlyList<ICard> Candidates, int? MostCards = null);

    private sealed record Candidate(ICard Card, int Kind, int Rank, int Position, ConvokeAssignment.Payer Payer, bool OnBattlefield);

    private sealed class Group(int kind, int rank, Candidate[] members, bool paysAsWellByMana)
    {
        public int Kind { get; } = kind;
        public int Rank { get; } = rank;
        public Candidate[] Members { get; } = members;

        /// <summary>Whether tapping a member for mana pays no worse than the
        /// part it would pay: it is left out (stays at none).</summary>
        public bool PaysAsWellByMana { get; } = paysAsWellByMana;
    }

    private readonly Player _caster;
    private readonly ManaCost _rest;
    private readonly int _maxPayers;
    private readonly ManaSpendContext _spend;
    private readonly ManaAvailability _mana;
    private readonly Func<ManaCost, ManaSpendContext, ManaAffordability> _canPay;
    private readonly IReadOnlyList<Kind> _kinds;
    private Group[]? _groups;
    private ConvokeAssignment.Payer[]? _open;
    private int[]? _start;
    private List<(HashSet<ICard> Eligible, bool Grouped)>? _objectCosts;
    private bool? _anyMayRemoveAnyPermanent;
    private bool? _landsStay;
    private IReadOnlyList<Candidate>? _recommended;
    private List<Candidate>? _found;

    /// <param name="caster">Who pays.</param>
    /// <param name="rest">The mana the objects pay part of: the total less what
    /// other payments have paid.</param>
    /// <param name="spend">The spend of the cast, with everything its other
    /// costs use already set aside (<see cref="ManaSpendContext.Withholds"/>).</param>
    /// <param name="mana">The mana abilities that count; only read to see what a
    /// candidate could do as a source.</param>
    /// <param name="canPay">Whether the caster's mana pays a rest under a spend
    /// (the resolver's one answer, with "spend as any colour" applied).</param>
    /// <param name="kinds">The keywords still to be asked, in the order they are.</param>
    internal PartPaymentSearch(
        Player caster, ManaCost rest, ManaSpendContext spend, ManaAvailability mana,
        Func<ManaCost, ManaSpendContext, ManaAffordability> canPay, IReadOnlyList<Kind> kinds)
    {
        _caster = caster;
        _rest = rest;
        _maxPayers = rest.TotalValue;
        _spend = spend;
        _mana = mana;
        _canPay = canPay;
        _kinds = kinds;
    }

    /// <summary>How many times the resolver was asked whether mana pays a rest.</summary>
    internal int Questions { get; private set; }

    /// <summary>Whether some choice of objects, each paying for one mana,
    /// leaves a rest the caster's mana pays (the cast is offered).</summary>
    internal bool Exists() => Find(recommend: false) is not null;

    /// <summary>
    /// The objects a bot should pay with, in the order it gives them up, or
    /// null when none pay. Everything that costs it nothing (the most of it),
    /// and beyond that the fewest it must give up, an attacker or a source of
    /// an ability before a mana source: any set with one of those fewer would
    /// have been found first.
    /// </summary>
    internal IReadOnlyList<ICard>? Recommend() => Find(recommend: true)?.Select(c => c.Card).ToList();

    /// <summary>The kind each recommended object pays as (a creature that is
    /// also an artifact pays as the later kind, convoke, which can pay {1} too).</summary>
    internal IReadOnlyList<(ICard Card, int Kind)>? RecommendByKind() =>
        Find(recommend: true)?.Select(c => (c.Card, c.Kind)).ToList();

    private IReadOnlyList<Candidate>? Find(bool recommend)
    {
        if (recommend && _recommended is not null) return _recommended;
        Prepare();
        if (!EnoughUnits()) return null;
        if (!Dfs(0, [], new int[_kinds.Count], recommend)) return null;
        var found = _found!.OrderBy(c => c.Position).ToList();
        if (recommend) _recommended = found;
        return found;
    }

    // ── The groups ──────────────────────────────────────────────────────

    private void Prepare()
    {
        if (_groups is not null) return;
        var owner = new Dictionary<ICard, int>(ReferenceEqualityComparer.Instance);
        for (var k = 0; k < _kinds.Count; k++)
            foreach (var card in _kinds[k].Candidates) owner[card] = k;

        var costColours = ConvokeAssignment.ColoursIn(_rest);
        var all = new List<Candidate>();
        for (var k = 0; k < _kinds.Count; k++)
        {
            var kind = _kinds[k];
            foreach (var candidate in kind.Candidates)
            {
                if (owner[candidate] != k) continue;
                var onBattlefield = candidate.IsPresentOnBattlefield;
                var payer = kind.Keyword.PaysItsColours && candidate is Permanent creature
                    ? new ConvokeAssignment.Payer(ConvokeAssignment.PayerOf(creature).Colours & costColours, true)
                    : ConvokeAssignment.Payer.Generic;
                if (_rest.PlainGeneric == 0 && ConvokeAssignment.For(_rest, [payer]).Paid < 1) continue;
                var rank = onBattlefield && candidate is Permanent permanent
                    ? TotalCostPayments.TapRank(permanent, preserveBlockers: !kind.Keyword.PaysItsColours)
                    : kind.Keyword.IsFree(candidate) ? 0 : TotalCostPayments.DelveResourceRank(candidate);
                all.Add(new Candidate(candidate, k, rank, all.Count, payer, onBattlefield));
            }
        }

        var byKey = new Dictionary<string, List<Candidate>>();
        var order = new List<(string Key, List<Candidate> Members)>();
        foreach (var candidate in all)
        {
            var key = KeyOf(candidate);
            if (!byKey.TryGetValue(key, out var members))
            {
                byKey[key] = members = [];
                order.Add((key, members));
            }
            members.Add(candidate);
        }

        var groups = order.Select(g => new Group(g.Members[0].Kind, g.Members[0].Rank, g.Members.ToArray(),
            PaysAsWellByMana(g.Members[0], g.Key))).ToList();
        // What costs a bot something is decided first, the latest first: it is
        // given up last. What costs nothing comes last, the earliest first.
        _groups = groups.Where(g => g.Rank > 0).OrderByDescending(g => g.Rank).ThenByDescending(g => g.Members[0].Position)
            .Concat(groups.Where(g => g.Rank == 0).OrderBy(g => g.Members[0].Position)).ToArray();
        // One suffix per depth, sharing storage. Extra identical payers
        // beyond the number of units cannot change a relaxed assignment.
        _start = new int[_groups.Length + 1];
        var open = new List<ConvokeAssignment.Payer>();
        for (var i = 0; i < _groups.Length; i++)
        {
            open.AddRange(_groups[i].Members.Take(_maxPayers).Select(m => m.Payer));
            _start[i + 1] = open.Count;
        }
        _open = open.ToArray();
    }

    /// <summary>
    /// What makes two objects one group: whatever the payment could tell them
    /// apart by. The same keyword, the same rank in what a bot gives up first,
    /// the same payment (generic, or the colours of the cost it could pay), the
    /// same mana it can make by itself (none, or only plain taps making the same
    /// mana), and the same part in every cost that takes objects (a sacrifice, a
    /// tap, a discard: eligible for it or not). An object a cost with a group
    /// condition could take, or that an ability that may take any permanent
    /// could take, is its own group, as is one with any ability the resolver
    /// orders. A wrong split costs time only; a wrong merge would be a defect,
    /// so everything not named here is its own group.
    /// </summary>
    private string KeyOf(Candidate c)
    {
        var identity = $"#{c.Position}";
        var head = $"{c.Kind}/{c.Rank}/{c.Payer.Colours}/{c.Payer.Convokes}";
        if (AnyMayRemoveAnyPermanent() || _spend.ObjectNominations?.Values.Any(n =>
                n.Objects.Contains(c.Card, ReferenceEqualityComparer.Instance)) == true) return identity;

        var bits = new System.Text.StringBuilder();
        foreach (var (eligible, grouped) in ObjectCosts())
        {
            var eligibleHere = eligible.Contains(c.Card);
            if (eligibleHere && grouped) return identity;
            bits.Append(eligibleHere ? '1' : '0');
        }
        if (!c.OnBattlefield) return $"{head}/{bits}";

        var abilities = _mana.AbilitiesOf(c.Card);
        if (abilities.Count == 0) return $"{head}/{bits}/-";
        // IsPlain also admits sources that share a life or energy budget.
        // Those are neither interchangeable nor a free substitute for a tap.
        if (!abilities.All(ManaPaymentResolver.IsFree)
            || !ManaPaymentResolver.IsPlain(abilities, _rest.Snow > 0, LandsStay())
            || _caster.Game?.Services.Triggers.HasManaAdded == true) return identity;
        var outputs = Outputs(c);
        return $"{head}/{bits}/{string.Join(',', outputs.Select(o => $"{o.White}.{o.Blue}.{o.Black}.{o.Red}.{o.Green}.{o.Colorless}"))}";
    }

    private List<ManaCounts> Outputs(Candidate c) =>
        _mana.OutputsOf(c.Card).Distinct()
            .OrderBy(o => o.White).ThenBy(o => o.Blue).ThenBy(o => o.Black).ThenBy(o => o.Red).ThenBy(o => o.Green).ThenBy(o => o.Colorless)
            .ToList();

    /// <summary>
    /// Whether the mana a member makes by tapping pays everything it would pay
    /// as a part, and is as easy to get: every ability of it is a plain tap
    /// and together they make mana of every colour it could pay. Tapping it for
    /// mana then pays the same symbol, and keeps the cost free of one more
    /// reserved object, so no better answer has it pay a part.
    /// </summary>
    private bool PaysAsWellByMana(Candidate c, string key)
    {
        if (!c.OnBattlefield || key.StartsWith('#') || _mana.AbilitiesOf(c.Card).Count == 0) return false;
        var outputs = Outputs(c);
        if (!outputs.Any(o => o.Total > 0)) return false;
        for (var i = 0; i < 5; i++)
        {
            if ((c.Payer.Colours & (1 << i)) == 0) continue;
            var colour = i switch { 0 => ManaColor.White, 1 => ManaColor.Blue, 2 => ManaColor.Black, 3 => ManaColor.Red, _ => ManaColor.Green };
            if (!outputs.Any(o => o[colour] > 0)) return false;
        }
        return true;
    }

    private bool AnyMayRemoveAnyPermanent() =>
        _anyMayRemoveAnyPermanent ??= _mana.Abilities.SelectMany(s => s.Abilities).Any(ManaPaymentResolver.MayRemoveAnyPermanent);

    private bool LandsStay() =>
        _landsStay ??= !ManaPaymentResolver.MayChangeTheLands(_mana.Abilities.SelectMany(s => s.Abilities));

    private List<(HashSet<ICard> Eligible, bool Grouped)> ObjectCosts()
    {
        if (_objectCosts is not null) return _objectCosts;
        var costs = new List<(HashSet<ICard>, bool)>();
        // A later activation can see which card an earlier one removed,
        // even when the two cards met exactly the same eligibility tests.
        var readsObjects = _mana.Abilities.SelectMany(s => s.Abilities).Any(a =>
            ManaPaymentState.BaseAbility(a) is ManaAbility
                { OutputRead.From: ManaReadFrom.Graveyard or ManaReadFrom.Battlefield } or ManaAbility
                { ConditionRead.From: ManaReadFrom.Graveyard or ManaReadFrom.Battlefield or ManaReadFrom.CouldProduce });
        foreach (var (_, abilities) in _mana.Abilities)
            foreach (var ability in abilities)
                if (ManaPaymentState.CardChoiceOf(ability, _caster) is { } part)
                    costs.Add(Describe(part, readsObjects && part.Cost is not ITapChoiceCost));
        if (_spend.ObjectCosts is { } entries)
            foreach (var entry in entries)
                if ((entry.Part ?? entry.Read(_caster).Part) is { } part) costs.Add(Describe(part));
        return _objectCosts = costs;

        static (HashSet<ICard>, bool) Describe(ObjectPayment.Part part, bool distinguish = false) =>
            (new HashSet<ICard>(part.Eligible, ReferenceEqualityComparer.Instance),
                distinguish || part.GroupSelection is { } selection && (selection.HasGroupConditions || selection.HasSlotFilters));
    }

    // ── The search ──────────────────────────────────────────────────────

    // An optimistic bound before letting open groups both tap and make
    // mana. A tap-only source can do just one of those. A repeatable
    // sacrifice for one mana shares its fuel with the payers too: count
    // each eligible permanent once, plus any mana it could tap for before
    // being sacrificed. Leave other repeatable or growing outputs unbounded.
    private bool EnoughUnits()
    {
        if (_caster.Game?.Services.Triggers.HasManaAdded == true) return true;
        var need = _rest.CheapestTotal - _rest.PhyrexianPips.Count;
        long units = _caster.ManaPool.Total;
        if (units >= need) return true;
        var payers = new HashSet<ICard>(_groups!.SelectMany(g => g.Members).Select(m => m.Card),
            ReferenceEqualityComparer.Instance);
        var fuel = new HashSet<ICard>(ReferenceEqualityComparer.Instance);
        foreach (var (card, abilities) in _mana.Abilities)
        {
            if (abilities.Any(ManaPaymentState.CanShowMoreLater)) return true;
            var output = _mana.OutputsOf(card).Select(o => o.Total).DefaultIfEmpty().Max();
            if (ManaPaymentState.CanUseMoreThanOnce(abilities))
            {
                if (output > 1) return true;
                foreach (var ability in abilities)
                {
                    if (ManaPaymentState.SacrificeOf(ability) is not { SacrificeCount: > 0 } sacrifice) return true;
                    fuel.UnionWith(sacrifice.EligiblePermanents(_caster));
                }
                continue;
            }
            units += output;
            if (output > 0 && abilities.All(a => a.TapsAsCost)) payers.Remove(card);
        }
        payers.UnionWith(fuel);
        return units + payers.Count >= need;
    }

    private bool Dfs(int at, List<Candidate> chosen, int[] kindsUsed, bool recommend)
    {
        if (!Relaxed(chosen, at, recommend)) return false;
        var groups = _groups!;
        if (at == groups.Length)
        {
            _found = [.. chosen];
            return true;
        }

        var group = groups[at];
        var limit = Math.Min(group.Members.Length, Math.Max(0, _maxPayers - chosen.Count));
        if (_kinds[group.Kind].MostCards is { } most) limit = Math.Min(limit, Math.Max(0, most - kindsUsed[group.Kind]));
        if (group.PaysAsWellByMana) limit = 0;

        // What costs a bot something is added only as it must be; what costs it
        // nothing, as much as pays.
        var up = recommend && group.Rank > 0;
        for (var step = 0; step <= limit; step++)
        {
            var count = up ? step : limit - step;
            var before = chosen.Count;
            chosen.AddRange(group.Members.Take(count));
            kindsUsed[group.Kind] += count;
            var each = count == 0 || EachPays(chosen);
            var done = each && Dfs(at + 1, chosen, kindsUsed, recommend);
            kindsUsed[group.Kind] -= count;
            if (done) return true;
            chosen.RemoveRange(before, chosen.Count - before);
            // More of the same group cannot pay together either.
            if (!each && up) break;
        }
        return false;
    }

    private bool EachPays(List<Candidate> chosen) =>
        ConvokeAssignment.For(_rest, chosen.Select(c => c.Payer)).Paid == chosen.Count;

    /// <summary>
    /// The question that cannot say no wrongly: the chosen objects are set aside,
    /// and every member of the groups from <paramref name="at"/> on both pays
    /// for as many mana as can be paid that way and stays available for mana.
    /// Whatever completes the choice pays a rest this one also pays (a payer
    /// that the maximum assignment adds only leaves less to pay, and an object
    /// not set aside only adds mana). At the end no group is open and the
    /// answer is exact.
    /// </summary>
    private bool Relaxed(List<Candidate> chosen, int at, bool recommend)
    {
        var payers = chosen.Select(c => c.Payer).Concat(_open!.Skip(_start![at]));
        var rests = ConvokeAssignment.Undominated(ConvokeAssignment.For(_rest, payers).Rests);
        var spend = Reserve(chosen);
        foreach (var rest in rests)
        {
            Questions++;
            var result = _canPay(rest, spend);
            if (result == ManaAffordability.Payable || !recommend && _mana.CanProceed(result)) return true;
        }
        return false;
    }

    private ManaSpendContext Reserve(List<Candidate> chosen)
    {
        if (chosen.Count == 0) return _spend;
        return _spend
            .Withholding(chosen.Where(c => c.OnBattlefield).Select(c => c.Card).ToArray())
            .Taking(chosen.Where(c => !c.OnBattlefield).Select(c => c.Card).ToArray());
    }
}
