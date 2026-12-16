namespace Majik.Core.Combat;

/// <summary>
/// One weighted capacitated matching of blockers to attackers (CR 509.1), solved as a min-cost flow
/// source → blocker → attacker → sink. A unit on a blocker → attacker arc is one block. A compulsory unit (an attacker's
/// lower quota, or the two different blockers a "can't block alone" split asks for) carries a reward above every other,
/// so it is filled whenever it can be. A blocker is two nodes, so that one capacity covers every way into it; a reward
/// for a participant belongs on the arc between them, or on the attacker's arc to the sink. The arrays are reused from
/// solve to solve.
/// </summary>
internal sealed class BlockMatching
{
    private const int Source = 0;
    private const int Gate = 1;

    private readonly int _blockers;
    private readonly int _blockerIn = 2;
    private readonly int _blockerOut;
    private readonly int _attackerStart;
    private readonly int _sink;
    private readonly CombatDeclarationRules.BlockSearchWork? _work;

    // Arc 2k is a forward arc and 2k + 1 its reverse; a node's arcs are walked in the order they were added.
    private readonly int[] _head;
    private readonly int[] _tail;
    private readonly long[] _potential;
    private readonly long[] _distance;
    private readonly int[] _via;
    private readonly PriorityQueue<int, (long Distance, long Order)> _queue = new();
    private readonly List<int> _to = new();
    private readonly List<int> _next = new();
    private readonly List<int> _remaining = new();
    private readonly List<long> _cost = new();
    private readonly List<int> _compulsory = new();

    public BlockMatching(int blockers, int attackers, CombatDeclarationRules.BlockSearchWork? work)
    {
        _blockers = blockers;
        _blockerOut = _blockerIn + blockers;
        _attackerStart = _blockerOut + blockers;
        _sink = _attackerStart + attackers;
        _work = work;
        _head = new int[_sink + 1];
        _tail = new int[_sink + 1];
        _potential = new long[_sink + 1];
        _distance = new long[_sink + 1];
        _via = new int[_sink + 1];
    }

    /// <summary>The arcs of the largest graph built so far, reverse arcs included.</summary>
    public int Arcs => _to.Count;

    public void Clear()
    {
        Array.Fill(_head, -1);
        _to.Clear();
        _next.Clear();
        _remaining.Clear();
        _cost.Clear();
        _compulsory.Clear();
    }

    /// <summary>A creature that can block <paramref name="capacity"/> attackers.</summary>
    public void AddBlocker(int blocker, int capacity)
    {
        Connect(Source, _blockerIn + blocker, capacity, 0);
        Connect(_blockerIn + blocker, _blockerOut + blocker, capacity, 0);
    }

    /// <summary>One of the different blockers <see cref="RequireBlockers"/> counts.</summary>
    public void CountsTowardsRequired(int blocker) => Connect(Gate, _blockerIn + blocker, 1, 0);

    /// <summary>At least <paramref name="count"/> different blockers block something (CR 506.5).</summary>
    public void RequireBlockers(int count, long reward) => _compulsory.Add(Connect(Source, Gate, count, -reward));

    /// <summary>The pair's block, and the number to read it back by.</summary>
    public int AddPair(int blocker, int attacker, long reward) =>
        Connect(_blockerOut + blocker, _attackerStart + attacker, 1, -reward);

    /// <summary>An attacker's way to the sink, where at least <paramref name="quota"/> blockers must arrive
    /// (CR 509.1b, 702.111b); 0 is no lower limit.</summary>
    public void AddAttacker(int attacker, int quota, long quotaReward)
    {
        if (quota > 0) _compulsory.Add(Connect(_attackerStart + attacker, _sink, quota, -quotaReward));
        Connect(_attackerStart + attacker, _sink, Math.Max(_blockers - quota, 0), 0);
    }

    public bool Took(int pair) => _remaining[pair] == 0;

    /// <summary>Maximizes the reward; false when a compulsory unit can't be filled.</summary>
    public bool Maximize()
    {
        // Initially only forward arcs have capacity. Their topological order gives
        // feasible potentials for Dijkstra once reverse arcs become available.
        Array.Clear(_potential);
        for (var node = 0; node < _sink; node++)
            for (var arc = _head[node]; arc >= 0; arc = _next[arc])
                if (_remaining[arc] > 0)
                    _potential[_to[arc]] = Math.Min(_potential[_to[arc]], checked(_potential[node] + _cost[arc]));

        while (true)
        {
            Array.Fill(_distance, long.MaxValue);
            Array.Fill(_via, -1);
            _queue.Clear();
            _distance[Source] = 0;
            long order = 0;
            _queue.Enqueue(Source, (0, order++));
            while (_queue.TryDequeue(out var at, out var priority))
            {
                if (priority.Distance != _distance[at]) continue;
                for (var arc = _head[at]; arc >= 0; arc = _next[arc])
                {
                    if (_remaining[arc] == 0) continue;
                    if (_work is not null) _work.Steps++;
                    var to = _to[arc];
                    var next = checked(_distance[at] + _cost[arc] + _potential[at] - _potential[to]);
                    if (next >= _distance[to]) continue;
                    _distance[to] = next;
                    _via[to] = arc;
                    _queue.Enqueue(to, (next, order++));
                }
            }

            if (_via[_sink] < 0 || _distance[_sink] + _potential[_sink] - _potential[Source] >= 0) break;
            for (var i = 0; i < _potential.Length; i++)
                if (_distance[i] != long.MaxValue) _potential[i] += _distance[i];
            for (var at = _sink; at != Source;)
            {
                var arc = _via[at];
                _remaining[arc]--;
                _remaining[arc ^ 1]++;
                at = _to[arc ^ 1];
            }
            if (_work is not null) _work.Augmentations++;
        }

        foreach (var arc in _compulsory)
            if (_remaining[arc] > 0) return false;
        return true;
    }

    private int Connect(int from, int to, int capacity, long cost)
    {
        var arc = _to.Count;
        Add(from, to, capacity, cost);
        Add(to, from, 0, -cost);
        return arc;
    }

    private void Add(int from, int to, int capacity, long cost)
    {
        var arc = _to.Count;
        _to.Add(to);
        _next.Add(-1);
        _remaining.Add(capacity);
        _cost.Add(cost);
        if (_head[from] < 0) _head[from] = arc;
        else _next[_tail[from]] = arc;
        _tail[from] = arc;
    }
}
