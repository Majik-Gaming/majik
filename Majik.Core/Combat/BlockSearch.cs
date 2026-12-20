using Pair = Majik.Core.Combat.BlockBoard.Pair;

namespace Majik.Core.Combat;

/// <summary>
/// CR 509.1c — the declaration obeying the most requirements among those that break no restriction (509.1b), found
/// exactly by branch and bound. It is never a greedy guess and it has no cutoff or time limit.
/// <para>
/// A node is one matching (<see cref="BlockMatching"/>) with the two restrictions on a whole declaration relaxed: an
/// attacker that needs several blockers (CR 509.1b, 702.111b) may have fewer, and a creature that can't block alone
/// (CR 506.5) may be alone. An attacker's maximum is an upper capacity in the matching itself. The matching's value
/// bounds every legal declaration below it. A node whose matching breaks neither relaxed restriction is a legal
/// declaration. When a matching breaks one, the search splits on it into cases that
/// together hold every legal declaration: the attacker stays unblocked or gets its minimum; or no creature that can't
/// block alone blocks, or two different creatures block. Best bounds first.
/// </para>
/// <para>
/// The work: with q attackers that need several blockers and could get them, at most 2^(q+1) - 1 matchings, and
/// 2^(q+2) - 1 with a creature that can't block alone. Identical attackers of which only one can ever be blocked count
/// once. Arbitrary minimums make this exponential (three blockers per attacker over shared creatures is set packing);
/// the answer stays exact.
/// </para>
/// </summary>
internal sealed class BlockSearch
{
    private enum AttackerCase : byte { Relaxed, Unblocked, Quota }

    private enum AloneCase : byte { Relaxed, Without, Company }

    private sealed record Node(AttackerCase[] Attackers, AloneCase Alone, List<int> Chosen, long Value);

    private readonly IReadOnlyList<Pair> _pairs;
    private readonly int[] _capacities;
    private readonly bool[] _cantBlockAlone;
    private readonly int[] _minimums;
    private readonly int[]? _maximums;
    private readonly bool _hasAttackerLimits;
    private readonly CombatDeclarationRules.BlockSearchWork? _work;
    private readonly long[] _values;
    private readonly long _scale;
    private readonly int _maxKept;
    private readonly bool[] _usable;
    private readonly long _total;
    private readonly int[] _order;
    private readonly int[] _degrees;
    private readonly int[] _blockerUse;
    private BlockMatching? _matching;
    private int[]? _arcs;

    /// <param name="pairs">The pairs a declaration may use, the preferred ones first.</param>
    /// <param name="preferred">How many of them are preferred: among declarations obeying the same number of
    /// requirements, the one keeping more of them wins.</param>
    /// <param name="capacities">How many attackers each blocker can block (CR 509.1a).</param>
    /// <param name="cantBlockAlone">Which blockers can't block alone (CR 506.5).</param>
    /// <param name="minimums">How many blockers each attacker needs (CR 509.1b).</param>
    /// <param name="maximums">How many blockers each attacker can take, or null when none is limited (CR 509.1b).</param>
    public BlockSearch(IReadOnlyList<Pair> pairs, int preferred, int[] capacities, bool[] cantBlockAlone, int[] minimums,
        int[]? maximums, CombatDeclarationRules.BlockSearchWork? work)
    {
        _pairs = pairs;
        _capacities = capacities;
        _cantBlockAlone = cantBlockAlone;
        _minimums = minimums;
        _maximums = maximums;
        _work = work;
        _degrees = new int[minimums.Length];
        _blockerUse = new int[capacities.Length];
        _values = new long[pairs.Count];
        _usable = new bool[pairs.Count];

        // A preferred pair counts where its attacker can be blocked for some requirement, or where the preferred pairs
        // alone block it: a partial block that obeys nothing is dropped, not completed with creatures nobody named.
        var available = new int[minimums.Length];
        var kept = new int[minimums.Length];
        var obeying = new bool[minimums.Length];
        for (var i = 0; i < pairs.Count; i++)
        {
            var a = pairs[i].Attacker;
            available[a]++;
            if (i < preferred) kept[a]++;
            if (pairs[i].Weight > 0) obeying[a] = true;
        }
        _scale = preferred + 1L;
        _maxKept = preferred;
        // A relaxed matching can put one preferred blocker on each of many menace attackers. In a
        // declaration each blocked attacker with a quota consumes at least m slots, at least m-1
        // of them outside the largest blocker (one pair per creature). Bound how many can open.
        var m = int.MaxValue;
        var ordinary = 0;
        var wanted = 0;
        for (var a = 0; a < minimums.Length; a++)
        {
            _hasAttackerLimits |= MaximumAt(a) < available[a];
            if (minimums[a] == 1) ordinary++;
            else
            {
                m = Math.Min(m, minimums[a]);
                if (kept[a] > 0) wanted++;
            }
        }
        if (ordinary < minimums.Length && capacities.Length > 0)
        {
            var slots = capacities.Sum();
            var open = Math.Min(slots / m, (slots - capacities.Max()) / (m - 1));
            // Every wanted attacker left unblocked loses at least one preference. No blocker
            // can be assigned to more distinct attackers than can be blocked in total.
            _maxKept -= Math.Max(0, wanted - open);
            if (open < minimums.Length - ordinary && capacities.Max() > ordinary + open)
                _capacities = capacities.Select(c => Math.Min(c, ordinary + open)).ToArray();
        }
        for (var i = 0; i < pairs.Count; i++)
        {
            var a = pairs[i].Attacker;
            var counts = i < preferred && (minimums[a] == 1 || obeying[a] || kept[a] >= minimums[a]);
            _values[i] = checked(pairs[i].Weight * _scale + (counts ? 1 : 0));
            _total = checked(_total + _values[i]);
            // An attacker with fewer pairs than it needs can't be blocked at all (CR 509.1b).
            _usable[i] = available[a] >= minimums[a] && MaximumAt(a) >= minimums[a];
        }
        DropInterchangeable();

        // Each blocker's most valuable pairs, in the order the blockers and the pairs came.
        var rank = new int[capacities.Length];
        Array.Fill(rank, int.MaxValue);
        for (var i = 0; i < pairs.Count; i++) rank[pairs[i].Blocker] = Math.Min(rank[pairs[i].Blocker], i);
        _order = Enumerable.Range(0, pairs.Count).ToArray();
        Array.Sort(_order, (x, y) =>
        {
            var byBlocker = rank[pairs[x].Blocker].CompareTo(rank[pairs[y].Blocker]);
            if (byBlocker != 0) return byBlocker;
            var byValue = _values[y].CompareTo(_values[x]);
            return byValue != 0 ? byValue : x.CompareTo(y);
        });
    }

    /// <summary>The pairs of the declaration, by index; empty when blocking nothing is as good as anything.</summary>
    public List<int> Best()
    {
        var best = new List<int>();
        long bestValue = 0;
        // Highest bound first; among equals the newest, so that the search goes down before it goes wide.
        var queue = new PriorityQueue<(Node Node, int Attacker), (long Value, long Sequence)>(
            Comparer<(long Value, long Sequence)>.Create((x, y) =>
                x.Value != y.Value ? y.Value.CompareTo(x.Value) : y.Sequence.CompareTo(x.Sequence)));
        long sequence = 0;

        Consider(Solve(new AttackerCase[_minimums.Length], AloneCase.Relaxed));
        while (queue.TryDequeue(out var next, out var priority) && priority.Value > bestValue)
        {
            var (node, attacker) = next;
            // Pushed second, so examined first among equal bounds: the case that blocks with fewer creatures.
            if (attacker >= 0)
            {
                Consider(Solve(With(node.Attackers, attacker, AttackerCase.Quota), node.Alone));
                Consider(Solve(With(node.Attackers, attacker, AttackerCase.Unblocked), node.Alone));
            }
            else
            {
                Consider(Solve(node.Attackers, AloneCase.Company));
                Consider(Solve(node.Attackers, AloneCase.Without));
            }
        }
        return best;

        void Consider(Node? node)
        {
            if (node is null || node.Value <= bestValue) return;
            if (!Breaks(node, out var attacker))
            {
                (best, bestValue) = (node.Chosen, node.Value);
                if (_work is not null) _work.Candidates++;
                return;
            }
            // Only cap the preference part of the upper bound. The matching still optimizes
            // the original weights, and a legal witness is always scored at its actual value.
            var bound = node.Value - Math.Max(0, node.Value % _scale - _maxKept);
            if (bound <= bestValue) return;
            queue.Enqueue((node, attacker), (bound, sequence++));
            if (_work is not null) _work.PeakPending = Math.Max(_work.PeakPending, queue.Count);
        }
    }

    private static AttackerCase[] With(AttackerCase[] cases, int attacker, AttackerCase to)
    {
        var copy = (AttackerCase[])cases.Clone();
        copy[attacker] = to;
        return copy;
    }

    // Whether the node's matching breaks a restriction on the whole declaration: an attacker with too few blockers
    // (its index), or a creature blocking alone that can't (-1).
    private bool Breaks(Node node, out int attacker)
    {
        attacker = -1;
        Array.Clear(_degrees);
        foreach (var i in node.Chosen) _degrees[_pairs[i].Attacker]++;
        for (var a = 0; a < _degrees.Length; a++)
        {
            if (_degrees[a] == 0 || _degrees[a] >= _minimums[a]) continue;
            attacker = a;
            return true;
        }
        if (node.Alone != AloneCase.Relaxed || node.Chosen.Count == 0) return false;
        var lone = _pairs[node.Chosen[0]].Blocker;
        if (!_cantBlockAlone[lone]) return false;
        foreach (var i in node.Chosen)
            if (_pairs[i].Blocker != lone) return false;
        return true;
    }

    private Node? Solve(AttackerCase[] cases, AloneCase alone)
    {
        if (_work is not null) _work.Matchings++;
        var flows = _hasAttackerLimits || alone == AloneCase.Company || cases.Contains(AttackerCase.Quota);
        var chosen = flows ? Flow(cases, alone) : Greatest(cases, alone);
        if (chosen is null) return null;
        long value = 0;
        foreach (var i in chosen) value += _values[i];
        return new Node(cases, alone, chosen, value);
    }

    private bool Open(int pair, AttackerCase[] cases, AloneCase alone) =>
        _usable[pair] && cases[_pairs[pair].Attacker] != AttackerCase.Unblocked
        && (alone != AloneCase.Without || !_cantBlockAlone[_pairs[pair].Blocker]);

    private int MaximumAt(int attacker) => _maximums?[attacker] ?? int.MaxValue;

    // With no lower limit each blocker takes its most valuable pairs, whatever the others do.
    private List<int> Greatest(AttackerCase[] cases, AloneCase alone)
    {
        var chosen = new List<int>();
        Array.Clear(_blockerUse);
        foreach (var i in _order)
        {
            if (_work is not null) _work.Steps++;
            var blocker = _pairs[i].Blocker;
            if (_values[i] == 0 || !Open(i, cases, alone) || _blockerUse[blocker] == _capacities[blocker]) continue;
            _blockerUse[blocker]++;
            chosen.Add(i);
        }
        if (_work is not null) _work.Augmentations += chosen.Count;
        return chosen;
    }

    private List<int>? Flow(AttackerCase[] cases, AloneCase alone)
    {
        _matching ??= new BlockMatching(_capacities.Length, _minimums.Length, _work);
        _arcs ??= new int[_pairs.Count];
        var compulsory = checked(_total + 1);
        _matching.Clear();
        for (var b = 0; b < _capacities.Length; b++)
        {
            _matching.AddBlocker(b, _capacities[b]);
            if (alone == AloneCase.Company) _matching.CountsTowardsRequired(b);
        }
        if (alone == AloneCase.Company) _matching.RequireBlockers(2, compulsory);
        for (var i = 0; i < _pairs.Count; i++)
            _arcs[i] = Open(i, cases, alone) ? _matching.AddPair(_pairs[i].Blocker, _pairs[i].Attacker, _values[i]) : -1;
        for (var a = 0; a < _minimums.Length; a++)
            _matching.AddAttacker(a, cases[a] == AttackerCase.Quota ? _minimums[a] : 0,
                Math.Min(MaximumAt(a), _capacities.Length), compulsory);

        var solved = _matching.Maximize();
        if (_work is not null) _work.PeakArcs = Math.Max(_work.PeakArcs, _matching.Arcs);
        if (!solved) return null;
        var chosen = new List<int>();
        for (var i = 0; i < _pairs.Count; i++)
            if (_arcs[i] >= 0 && _matching.Took(_arcs[i])) chosen.Add(i);
        return chosen;
    }

    // Attackers that need the same number of blockers from the same creatures, for the same value, are the same
    // attacker to the search. Where those creatures can't block two of them, one stands for all: whatever blocks
    // another could block it instead. The declaration offered and judged keeps every pair.
    private void DropInterchangeable()
    {
        var pairsOf = new List<int>?[_minimums.Length];
        for (var i = 0; i < _pairs.Count; i++)
            if (_usable[i] && _minimums[_pairs[i].Attacker] > 1)
                (pairsOf[_pairs[i].Attacker] ??= new()).Add(i);

        var seen = new HashSet<string>();
        for (var a = 0; a < pairsOf.Length; a++)
        {
            if (pairsOf[a] is not { } mine) continue;
            // How many blocks two such attackers could take from these creatures, against what two would need.
            if (mine.Sum(i => Math.Min(_capacities[_pairs[i].Blocker], 2)) >= 2 * _minimums[a]) continue;
            var key = (_maximums is null ? $"{_minimums[a]}:" : $"{_minimums[a]}-{MaximumAt(a)}:") + string.Join(',',
                mine.Select(i => (_pairs[i].Blocker, _values[i])).Order().Select(p => $"{p.Blocker}={p.Item2}"));
            if (seen.Add(key)) continue;
            foreach (var i in mine) _usable[i] = false;
        }
    }
}
