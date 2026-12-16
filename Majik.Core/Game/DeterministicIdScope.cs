using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Threading;
using Majik.Core.Players.Agents;
using Majik.Core.Random;

namespace Majik.Core.Game;

/// <summary>
/// PLAN 08 — a per-game <b>deterministic object-id source</b>. Completes the
/// determinism story the <see cref="LogicalClock"/> / pinned-seed work started:
/// the portal-facing object ids (<c>Card.InstanceId</c> → <c>cardId</c>,
/// <c>Spell.Id</c> → <c>stackId</c>, ability ids, <c>Player.Id</c> →
/// <c>controllerId</c>, <c>Target.Id</c>, <c>Emblem.Id</c>) were minted with
/// <see cref="System.Guid.NewGuid"/>, so a same-(seed, command-order) replay
/// produced DIFFERENT ids. Because the portal keys its reducer by these ids,
/// id-divergence blocked client-facing rehydration: <c>GameFacade.FromSnapshot</c>
/// could only reach STRUCTURAL equivalence, never id-identity.
///
/// <para>
/// This source replaces those <see cref="System.Guid.NewGuid"/> reads with a
/// strictly-increasing per-game counter folded together with the game seed into
/// a deterministic <see cref="System.Guid"/>. Because the counter is bumped at
/// the exact same construction points <see cref="System.Guid.NewGuid"/> was
/// read, the Nth object minted in a game (given the same seed + same command
/// order) ALWAYS gets the same id on replay. The id keeps the <see cref="Guid"/>
/// type at every call site, so the portal/JSON contract is unchanged — only the
/// SOURCE of the value moves from random to seed-derived.
/// </para>
///
/// <para>
/// <b>Cross-game uniqueness is intentionally given up.</b> Two concurrent games
/// started with the same seed mint the SAME id sequence. That is safe here
/// because every consumer of these ids is per-game scoped: the per-game
/// registries (<see cref="AgentRegistry"/>, <see cref="GameRandomRegistry"/>,
/// …) are ambient-scoped via <see cref="AmbientRegistryStore{TStore}"/> so a
/// <c>Player.Id</c> collision across games can't cross registries; the server's
/// Mongo <c>_id</c>/Redis keys are keyed by the (globally-unique, server-minted)
/// MATCH id, never by these in-game ids. See the global-uniqueness audit in the
/// PR that introduced this type.
/// </para>
/// </summary>
public interface IDeterministicIdSource
{
    /// <summary>
    /// Next deterministic <see cref="System.Guid"/> for this game. Strictly
    /// reproducible: the Nth call for a given seed always returns the same id.
    /// </summary>
    Guid NextId();
}

/// <summary>v2 game IDs in a dedicated keyed counter sequence.</summary>
[DebuggerDisplay("KeyedIdSource")]
internal sealed class KeyedIdSource : IDeterministicIdSource
{
    [DebuggerBrowsable(DebuggerBrowsableState.Never)]
    private readonly byte[] _key;
    [DebuggerBrowsable(DebuggerBrowsableState.Never)]
    private readonly bool _copy;
    [DebuggerBrowsable(DebuggerBrowsableState.Never)]
    private readonly Lock _gate = new();
    [DebuggerBrowsable(DebuggerBrowsableState.Never)]
    private ulong _counter;

    internal ulong Cursor
    {
        get { lock (_gate) return _counter; }
    }

    internal KeyedIdSource(byte[] key, bool copy = false) => (_key, _copy) = (key, copy);

    public Guid NextId()
    {
        ulong next;
        lock (_gate)
        {
            next = _counter = checked(_counter + 1);
        }
        return Compose(next);
    }

    private Guid Compose(ulong next)
    {
        Span<byte> input = stackalloc byte[sizeof(ulong)];
        BinaryPrimitives.WriteUInt64LittleEndian(input, next);
        Span<byte> digest = stackalloc byte[32];
        HMACSHA256.HashData(_key, input, digest);
        return new Guid(digest[..16]);
    }

    /// <summary>Whether this source has minted every one of <paramref name="ids"/>.</summary>
    internal bool HasMinted(IEnumerable<Guid> ids)
    {
        var minted = Cursor;
        var left = ids.ToHashSet();
        for (ulong n = 1; n <= minted && left.Count > 0; n++) left.Remove(Compose(n));
        return left.Count == 0;
    }

    /// <summary>Continue the copy's cursor in a separate source.</summary>
    internal KeyedIdSource ForACopy()
    {
        if (!_copy) throw new InvalidOperationException("Cannot fork a live ID source.");
        lock (_gate)
            return new KeyedIdSource(_key, copy: true) { _counter = _counter };
    }

    public override string ToString() => nameof(KeyedIdSource);
}

/// <summary>
/// Default <see cref="IDeterministicIdSource"/>: a thread-safe monotonic counter
/// folded with the game seed via SHA-256 into a stable <see cref="System.Guid"/>.
/// </summary>
public sealed class DeterministicIdSource : IDeterministicIdSource
{
    private int _seed;
    private long _counter;
    // Host construction metadata. The recipe keeps the offset, and neither the cards
    // nor simulated ID sources carry the construction history.
    private ConcurrentDictionary<Guid, long>? _shellOrdinals;

    /// <param name="seed">The game seed (the same <see cref="GameRandom.Seed"/>
    /// the run was started with). Folding the seed in means two games with
    /// different seeds get different id sequences, while replay (same seed)
    /// reproduces the sequence exactly.</param>
    public DeterministicIdSource(int seed) => _seed = seed;

    public Guid NextId() => NextId(out _);

    private Guid NextId(out long ordinal)
    {
        ordinal = Interlocked.Increment(ref _counter);
        return _domain == Domain.Live ? Compose(_seed, ordinal) : ComposeForACopy(_seed, ordinal, _domain);
    }

    internal Guid NextShellId()
    {
        var id = NextId(out var ordinal);
        if (_domain == Domain.Live) LazyInitializer.EnsureInitialized(ref _shellOrdinals).TryAdd(id, ordinal);
        return id;
    }

    internal long ShellOrdinal(Guid id) => _shellOrdinals?.TryGetValue(id, out var at) == true ? at : 0;

    // #6381 — what a save keeps to make a live sequence again. A copy's is never saved.
    internal (int Seed, long Counter)? LiveCursor =>
        _domain == Domain.Live ? (_seed, Interlocked.Read(ref _counter)) : null;

    internal static DeterministicIdSource At(int seed, long counter) => new(seed, counter, Domain.Live);

    // #4757 — the ids of a simulated copy of a game: their own sequence, so a
    // copy never advances the sequence its source game's replay depends on,
    // and never mints an id the source game has minted or will mint.
    private enum Domain : byte { Live, Copy, Names }

    private Domain _domain;

    private DeterministicIdSource(int seed, long counter, Domain domain)
    {
        _seed = seed;
        _counter = counter;
        _domain = domain;
    }

    /// <summary>
    /// The id source of a simulated copy of the game this one serves: the
    /// same seed in a sequence of its own. A copy of a copy continues from
    /// where the copy it is made from has got to (the objects that copy made
    /// keep their ids in it), without advancing it.
    /// </summary>
    internal DeterministicIdSource ForACopy() => _domain == Domain.Live
        ? new(_seed, 0, Domain.Copy)
        : new(_seed, Interlocked.Read(ref _counter), _domain);

    // #6031 — a game's id seed can be its shuffle seed (CR 401.2), so a copy that renames its identities
    // (Simulation.SeatCanonicalForm) takes them from a sequence with no seed of any game. A source already in
    // that sequence goes on in it, past every name it has given.
    /// <summary>The source of the new names of the copy this one serves.</summary>
    internal DeterministicIdSource ForNames() =>
        new(seed: 0, _domain == Domain.Names ? Interlocked.Read(ref _counter) : 0, Domain.Names);

    /// <summary>Go on where <paramref name="names"/> is: what a renamed copy makes from now takes its ids from
    /// the same sequence as its names.</summary>
    internal void GoOnFrom(DeterministicIdSource names) =>
        (_seed, _counter, _domain) = (names._seed, Interlocked.Read(ref names._counter), names._domain);

    /// <summary>The id source of a copy of a game that has none.</summary>
    internal static DeterministicIdSource ForACopyOfNoSource() => new(seed: 0, counter: 0, Domain.Copy);

    private static Guid ComposeForACopy(int seed, long counter, Domain domain)
    {
        // One byte longer than Compose's input: no id of the two sequences is
        // the hash of the same bytes.
        Span<byte> input = stackalloc byte[13];
        BinaryPrimitives.WriteInt32LittleEndian(input[..4], seed);
        BinaryPrimitives.WriteInt64LittleEndian(input[4..12], counter);
        input[12] = (byte)domain;

        Span<byte> digest = stackalloc byte[32];
        SHA256.HashData(input, digest);

        return new Guid(digest[..16]);
    }

    /// <summary>
    /// Deterministically compose (seed, counter) into a <see cref="System.Guid"/>.
    /// SHA-256 over the 12 little-endian bytes of (seed, counter) gives a
    /// well-distributed digest; the first 16 bytes become the Guid. Stable
    /// across processes/runtimes/architectures (no endianness or hash-seed
    /// dependence), so a snapshot replayed on a different host reproduces the
    /// same ids.
    /// </summary>
    internal static Guid Compose(int seed, long counter)
    {
        Span<byte> input = stackalloc byte[12];
        BinaryPrimitives.WriteInt32LittleEndian(input[..4], seed);
        BinaryPrimitives.WriteInt64LittleEndian(input[4..], counter);

        Span<byte> digest = stackalloc byte[32];
        SHA256.HashData(input, digest);

        return new Guid(digest[..16]);
    }
}

/// <summary>
/// Ambient accessor for the active per-game <see cref="IDeterministicIdSource"/>.
///
/// <para>
/// Installed for the duration of a game's run via <see cref="Push"/> (an
/// <see cref="System.Threading.AsyncLocal{T}"/> scope that flows across the
/// engine's <c>await</c> continuations), exactly mirroring
/// <see cref="LogicalClockScope"/>. Every object constructed while the game
/// advances — on whatever threadpool thread a continuation resumes on — mints
/// its id from THIS game's source. Concurrent games run on independent async
/// flows and therefore mint from independent sources (so a parallel game never
/// steals this game's counter).
/// </para>
///
/// <para>
/// When NO per-game source is installed (the bulk of the unit-test suite, which
/// constructs cards / abilities / players directly with no surrounding game),
/// <see cref="NewId"/> falls back to <see cref="System.Guid.NewGuid"/> — the
/// pre-existing behaviour. So direct-construction tests keep getting globally
/// unique random ids and are unaffected; only objects minted INSIDE a pushed
/// game scope become deterministic.
/// </para>
/// </summary>
public static class DeterministicIdScope
{
    private readonly record struct ActiveSource(IDeterministicIdSource Source, bool RecordsShells);

    private static readonly AsyncLocal<ActiveSource?> _ambient = new();

    /// <summary>
    /// The active deterministic id source for the current async flow, or
    /// <c>null</c> when none is installed (direct-construction tests).
    /// </summary>
    public static IDeterministicIdSource? Current => _ambient.Value?.Source;

    /// <summary>
    /// The id every reseeded call site uses in place of
    /// <see cref="System.Guid.NewGuid"/>: the per-game deterministic id when a
    /// scope is installed, otherwise a fresh random <see cref="System.Guid"/>
    /// (preserving the prior behaviour for scope-less construction).
    /// </summary>
    public static Guid NewId()
    {
        var source = Current;
        if (source is KeyedIdSource) return source.NextId();
        if (GameRandomRegistry.RequiresPrivateSources)
            throw new InvalidOperationException("The private game has no bound ID source.");
        return source?.NextId() ?? Guid.NewGuid();
    }

    internal static Guid NewCardId() =>
        _ambient.Value is { RecordsShells: true, Source: DeterministicIdSource source }
        && !GameRandomRegistry.RequiresPrivateSources ? source.NextShellId() : NewId();

    // #6381 — what a process makes once and keeps must take no id of the game that happens to ask first: a
    // game restored in the same process would mint one fewer than the game it replays.
    internal static IDisposable PushOutsideAnyGame() => Push(new KeyedIdSource(RandomNumberGenerator.GetBytes(32)));

    /// <summary>
    /// Install <paramref name="source"/> as the ambient id source for the
    /// current async flow until the returned scope is disposed. Nesting restores
    /// the previous source on dispose.
    /// </summary>
    public static IDisposable Push(IDeterministicIdSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return Replace(source);
    }

    internal static IDisposable Replace(IDeterministicIdSource? source) => Install(source, recordsShells: true);

    internal static IDisposable PushForGame(IDeterministicIdSource source) => Install(source, recordsShells: false);

    private static IDisposable Install(IDeterministicIdSource? source, bool recordsShells)
    {
        var scope = new Scope(_ambient.Value);
        _ambient.Value = source is null ? null : new ActiveSource(source, recordsShells);
        return scope;
    }

    /// <summary>
    /// Install <paramref name="source"/> as the ambient id source ONLY if no
    /// source is currently active; otherwise return a no-op handle that leaves
    /// the existing source in place. Used by the game driver so that when a
    /// replay/determinism harness has already installed ONE source spanning both
    /// the initial-board construction and the run, the driver continues that
    /// source's monotonic counter instead of restarting it (which would collide
    /// run-minted ids with the board ids). When nothing is active the driver
    /// installs its own seed-derived source as before.
    /// </summary>
    public static IDisposable PushIfNone(IDeterministicIdSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        return Current is null ? Push(source) : NoopScope.Instance;
    }

    private sealed class NoopScope : IDisposable
    {
        public static readonly NoopScope Instance = new();
        public void Dispose() { }
    }

    private sealed class Scope(ActiveSource? previous) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _ambient.Value = previous;
        }
    }
}
