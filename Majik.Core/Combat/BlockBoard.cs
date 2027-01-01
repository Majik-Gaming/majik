using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players.Agents;

namespace Majik.Core.Combat;

/// <summary>The indexed pairs and restrictions of one declare-blockers offer (CR 509.1).</summary>
internal sealed class BlockBoard
{
    internal sealed record Option(Permanent Blocker, IReadOnlyList<Permanent> Attackers,
        int Capacity, bool CantBlockAlone, int EachAttackerRequirements);
    /// <summary>One legal pair: the indexes of its blocker and attacker, the requirements its block obeys and whether
    /// blocking it costs something (CR 509.1c–d).</summary>
    internal readonly record struct Pair(int Blocker, int Attacker, int Weight, bool Taxed, bool NamesPair = false);

    private readonly IReadOnlyList<Permanent> _attackers;
    private readonly int[] _minimums;
    private readonly int[]? _maximums;
    private readonly HashSet<Permanent> _eligible;
    private readonly Dictionary<(Permanent, Permanent), Pair> _pairs = new();
    private readonly ContinuousEffectsService? _effects;
    private readonly CombatDeclarationRules.BlockSearchWork? _work;
    private BlockPlan? _default;
    private int? _maximum;

    public BlockBoard(IReadOnlyList<Permanent> attackers, IReadOnlyList<Permanent> blockers,
        ContinuousEffectsService? effects, Func<Permanent, Permanent, bool>? taxed,
        CombatDeclarationRules.BlockSearchWork? work = null, Players.Player? defender = null)
    {
        _effects = effects;
        _work = work;
        _attackers = attackers.Distinct().ToArray();
        _minimums = _attackers.Select(CombatDeclarationRules.MinBlockers).ToArray();
        // CR 509.1c, 702.1 — each instance of the requirement is its own requirement for each able blocker.
        var lures = _attackers.Select(CombatAbilities.AllAbleBlockerInstances).ToArray();
        _eligible = new HashSet<Permanent>(ReferenceEqualityComparer.Instance);
        // Whether each attacker can't be blocked at all, asked once, when a creature that can block first meets it.
        var unblockable = new bool?[_attackers.Count];
        for (var a = 0; a < _attackers.Count; a++)
        {
            if (CombatDeclarationRules.MaxBlockers(_attackers[a], effects) is not { } maximum) continue;
            if (_maximums is null)
            {
                _maximums = new int[_attackers.Count];
                Array.Fill(_maximums, int.MaxValue);
            }
            _maximums[a] = maximum;
            if (maximum < _minimums[a]) unblockable[a] = true;
        }
        var answers = DeclarationAnswers.ForOneOffer();
        var ruleService = effects ?? (_attackers.Count > 0 ? _attackers[0].ActiveEffects : null)
            ?? (blockers.Count > 0 ? blockers[0].ActiveEffects : null);
        var requirements = ruleService?.BlockRequirementWeights(blockers, _attackers);
        for (var b = 0; b < blockers.Count; b++)
        {
            var blocker = blockers[b];
            if (defender is not null && !ReferenceEquals(blocker.Controller ?? blocker.Owner, defender)) continue;
            if (!_eligible.Add(blocker)) continue;
            var fx = effects ?? blocker.ActiveEffects;
            var required = fx?.BlockEachAttackerRequirements(blocker) ?? 0;
            var legal = new List<Permanent>();
            if (BlockLegality.BlockerRefusal(blocker, fx, ref answers) is not null) continue;
            for (var a = 0; a < _attackers.Count; a++)
            {
                var attacker = _attackers[a];
                if (!BlockLegality.OfferedPair(blocker, attacker, effects, ref unblockable[a], ref answers)) continue;
                legal.Add(attacker);
                var pairRequirements = requirements?[b, a] ?? 0;
                _pairs.Add((blocker, attacker), new Pair(Options.Count, a, required + lures[a] + pairRequirements,
                    taxed?.Invoke(blocker, attacker) == true, NamesPair: pairRequirements > 0));
            }
            if (legal.Count == 0) continue;
            var capacity = (int)Math.Min(fx is null ? 1 : fx.BlockingCapacity(blocker) ?? legal.Count, legal.Count);
            Options.Add(new Option(blocker, legal, capacity,
                CombatDeclarationRules.HasMarker(blocker, CombatDeclarationRules.CantBlockAloneKeyword), required));
        }
    }

    public List<Option> Options { get; } = new();
    public int Maximum => _maximum ??= Obeyed(Default.Blockers.Select(d => _pairs[(d.Blocker, d.Attacker)]));
    public BlockPlan Default => _default ??= _pairs.Values.Any(p => p.Weight > 0 && !p.Taxed) ? Build([]) : BlockPlan.None;

    public int Weight(Permanent blocker, Permanent attacker) => _pairs[(blocker, attacker)].Weight;
    public bool Taxed(Permanent blocker, Permanent attacker) => _pairs[(blocker, attacker)].Taxed;

    // A registered cost may depend on game state outside the layer generation.
    public bool TaxesMatch(AttackRestrictionRegistry costs)
    {
        foreach (var ((blocker, attacker), pair) in _pairs)
            if (costs.IsTaxed(blocker, attacker) != pair.Taxed) return false;
        return true;
    }

    public string? Check(BlockPlan plan)
    {
        if (BlockRestrictionBroken(plan, out var obeyed) is { } broken) return broken;
        var maximum = Maximum;
        if (obeyed >= maximum) return null;

        var named = Default.Blockers.Where(pair => _pairs[(pair.Blocker, pair.Attacker)].NamesPair
                && !plan.Blockers.Contains(pair))
            .Select(pair => $"{pair.Blocker.Name} blocks {pair.Attacker.Name}").Distinct().ToArray();
        if (named.Length > 0)
            return $"This block declaration obeys {obeyed} of {maximum} requirements. A valid declaration includes {string.Join(", ", named)} (CR 509.1c).";
        var names = string.Join(", ", _pairs.Where(kv => kv.Value.Weight > 0 && !kv.Value.Taxed)
            .Select(kv => kv.Key.Item1.Name).Distinct());
        return $"This block declaration obeys {obeyed} of {maximum} requirements: {names} must block as able (CR 509.1c).";
    }

    private string? BlockRestrictionBroken(BlockPlan plan, out int obeyed)
    {
        obeyed = 0;
        if (plan.Blockers.Count == 0) return null;
        var seen = new HashSet<Pair>();
        var blockers = new Dictionary<int, int>();
        var attackers = new Dictionary<int, int>();
        foreach (var (blocker, attacker) in plan.Blockers)
        {
            if (!_pairs.TryGetValue((blocker, attacker), out var pair))
            {
                if (!_eligible.Contains(blocker)) return $"{blocker.Name} can't block because it is not an eligible blocker (CR 509.1a).";
                if (!_attackers.Contains(attacker)) return $"{attacker.Name} is not attacking this seat (not an attacking creature for this declaration, CR 509.1a).";
                if (BlockLegality.Refusal(blocker, attacker, _effects) is { } refusal)
                    return $"{BlockRefusal.Seen(blocker)} can't block {BlockRefusal.Seen(attacker)}: {refusal.Describe(blocker, attacker)} (CR 509.1b).";
                return $"{blocker.Name} can't block because it is not an eligible blocker (CR 509.1a).";
            }
            if (!seen.Add(pair)) return $"{blocker.Name} blocks {attacker.Name} more than once (CR 509.1a).";
            var count = blockers.GetValueOrDefault(pair.Blocker) + 1;
            blockers[pair.Blocker] = count;
            var capacity = Options[pair.Blocker].Capacity;
            if (count > capacity)
                return $"{blocker.Name} can block at most {capacity} attacker{(capacity == 1 ? "" : "s")} (CR 509.1a).";
            var maximum = _maximums?[pair.Attacker];
            if (_minimums[pair.Attacker] <= 1 && maximum is not < int.MaxValue) continue;
            var blocking = attackers.GetValueOrDefault(pair.Attacker) + 1;
            attackers[pair.Attacker] = blocking;
            if (blocking > maximum)
                return $"{attacker.Name} can't be blocked by more than {maximum} creature{(maximum == 1 ? "" : "s")} (CR 509.1b).";
        }
        obeyed = Obeyed(seen);
        foreach (var (a, count) in attackers)
            if (count < _minimums[a])
                return $"{_attackers[a].Name} can't be blocked except by {_minimums[a]} or more creatures (CR 509.1b).";
        var lone = seen.First().Blocker;
        return blockers.Count == 1 && Options[lone].CantBlockAlone
            ? $"{Options[lone].Blocker.Name} can't block alone (CR 506.5, 509.1b)." : null;
    }

    // CR 509.1c — how many requirements a declaration's distinct pairs obey: each pair by itself.
    private static int Obeyed(IEnumerable<Pair> pairs) => pairs.Sum(p => p.Weight);

    public BlockPlan Repair(BlockPlan plan)
    {
        if (Check(plan) is null) return plan;
        var preferred = plan.Blockers
            .Where(d => _pairs.ContainsKey((d.Blocker, d.Attacker)))
            .Select(d => _pairs[(d.Blocker, d.Attacker)]).Distinct().ToArray();
        return preferred.Length == 0 ? Default : Build(preferred);
    }

    // The exact search (BlockSearch) over the preferred pairs and every free one: no cost is ever added.
    private BlockPlan Build(Pair[] preferred)
    {
        var preferredSet = preferred.ToHashSet();
        var available = preferred.Concat(_pairs.Values.Where(p => !p.Taxed && !preferredSet.Contains(p))).ToArray();
        var search = new BlockSearch(available, preferred.Length, Options.Select(o => o.Capacity).ToArray(),
            Options.Select(o => o.CantBlockAlone).ToArray(), _minimums, _maximums, _work);
        var best = search.Best();
        if (best.Count == 0) return BlockPlan.None;
        var selected = best.Select(i => available[i]).ToArray();
        var chosen = selected.ToHashSet();
        return new BlockPlan(preferred.Where(chosen.Contains).Concat(selected.Where(p => !preferredSet.Contains(p)))
            .Select(p => new BlockerDeclaration(Options[p.Blocker].Blocker, _attackers[p.Attacker])).ToArray());
    }
}
