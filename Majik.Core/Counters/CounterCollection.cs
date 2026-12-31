using Majik.Core.Game;
using Majik.Core.Layers;
using Majik.Core.Simulation;

namespace Majik.Core.Counters;

/// <summary>
/// Mutable counter bag attached to a permanent. Add/Remove/Count by type.
/// Cancellation between +1/+1 and -1/-1 (CR 704.5q) is performed by
/// <see cref="Majik.Core.Rules.StateBasedActions"/>, not here.
/// </summary>
public sealed class CounterCollection
{
    private readonly Dictionary<CounterType, int> _counts = new();

    // CR 613.7c — when the counters of each kind were last put on.
    private Dictionary<CounterType, Timestamp>? _since;

    /// <summary>
    /// CR 613.7c — the game's timestamp authority, wired by the object the
    /// counters are on; unset, the one of the game the current flow is in.
    /// </summary>
    [field: NotCopied(CopyRule.ItsOwn, "The copied permanent's state names its own game's authority (CR 613.7c).")]
    internal Func<TimestampAuthority>? Stamps { get; set; }

    /// <summary>
    /// CR 613.7c — the timestamp of the counters of <paramref name="type"/>:
    /// each counter receives one as it is put on, and every counter of that
    /// kind already there receives the same one. No stamp when there is none.
    /// </summary>
    public Timestamp Since(CounterType type) =>
        _since is not null && _since.TryGetValue(type, out var stamp) ? stamp : default;

    /// <summary>Optional observer called after the game has applied the counter change.</summary>
    [field: NotCopied(CopyRule.LiveOnly, "An observer watches the game it was attached in.")]
    public Action? OnMutated { get; set; }

    // The owner receives the kind before observers run. Clearing the bag changes any kind.
    [field: NotCopied(CopyRule.ItsOwn, "The copied permanent's state invalidates its own layer service (CR 613).")]
    internal Action<CounterType?>? InvalidateCharacteristics { get; set; }

    private void Changed(CounterType? kind)
    {
        InvalidateCharacteristics?.Invoke(kind);
        OnMutated?.Invoke();
    }

    public int Count(CounterType type) =>
        _counts.TryGetValue(type, out var n) ? n : 0;

    internal (int Power, int Toughness) PowerToughnessShift()
    {
        var power = 0;
        var toughness = 0;
        foreach (var (kind, count) in _counts)
        {
            if (!CounterRules.TryPowerToughness(kind, out var dp, out var dt)) continue;
            power += count * dp;
            toughness += count * dt;
        }
        return (power, toughness);
    }

    public void Add(CounterType type, int amount = 1)
    {
        if (amount <= 0) return;
        _counts[type] = Count(type) + amount;
        // CR 613.7c — stamped as it is put on; the others of its kind with it.
        (_since ??= new())[type] = (Stamps?.Invoke() ?? TimestampAuthority.Current).ForACounter();
        Changed(type);
    }

    public void Remove(CounterType type, int amount = 1)
    {
        if (amount <= 0) return;
        Debit(type, amount);
        Changed(type);
    }

    // CR 704.5q: both counts change before the permanent or an observer reads them.
    internal void CancelOpposed(int amount)
    {
        Debit(CounterType.PlusOnePlusOne, amount);
        Debit(CounterType.MinusOneMinusOne, amount);
        InvalidateCharacteristics?.Invoke(null);
    }

    private void Debit(CounterType type, int amount)
    {
        var next = Math.Max(0, Count(type) - amount);
        if (next == 0)
        {
            _counts.Remove(type);
            _since?.Remove(type);
        }
        else _counts[type] = next;
    }

    /// <summary>
    /// CR 122 — remove EVERY counter of every type from this permanent at
    /// once ("remove all counters from target creature" — Suncleanser's
    /// creature mode, Vampire Hexmage, Oko's food-ification, etc.). Returns
    /// the total number of counters removed across all types.
    /// </summary>
    public int Clear()
    {
        if (_counts.Count == 0) return 0;
        var total = _counts.Values.Sum();
        _counts.Clear();
        _since?.Clear();
        Changed(null);
        return total;
    }

    public IReadOnlyDictionary<CounterType, int> All => _counts;

    /// <summary>The same counts, for a simulated copy of the object: nothing is
    /// put on anything, so nothing is notified.</summary>
    internal CounterCollection Copy()
    {
        var copy = new CounterCollection();
        foreach (var (type, n) in _counts) copy._counts[type] = n;
        if (_since is { Count: > 0 }) copy._since = new(_since);
        return copy;
    }

    public bool HasAny
    {
        get
        {
            foreach (var (_, count) in _counts)
                if (count > 0) return true;
            return false;
        }
    }

    // The counters of every kind together, without an enumerator on the heap: a condition asks it at each declaration.
    internal int Total
    {
        get
        {
            var total = 0;
            foreach (var count in _counts.Values) total += count;
            return total;
        }
    }
}
