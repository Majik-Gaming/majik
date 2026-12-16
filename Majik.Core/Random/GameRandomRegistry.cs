using Majik.Core.Game;
using Majik.Core.Players;

namespace Majik.Core.Random;

/// <summary>
/// Random sources for the current game flow. A card asks by what it draws, so a game with a private root
/// gives each purpose its own stream (#6385): <see cref="ForLibrary"/> to shuffle a library,
/// <see cref="ForOrder"/> to put cards somewhere in a random order, <see cref="ForChoice"/> to pick among
/// hidden cards (a random discard, CR 701.9b), <see cref="ForPublic"/> and <see cref="FlipCoin"/> for what everyone sees.
/// An integer-seeded game answers all of them with its one source. <see cref="Get"/> and
/// <see cref="Default"/> name no purpose: a private game refuses them, and engine code may not use them
/// (<c>BannedSymbols.txt</c>). Detached callers retain a lazy default.
/// </summary>
public static class GameRandomRegistry
{
    internal sealed record SeatStreams(GameRandom Opening, GameRandom Shuffle, GameRandom Order,
        GameRandom Choice, GameRandom Public)
    {
        internal GameRandom For(RandomPurpose purpose) => purpose switch
        {
            RandomPurpose.Opening => Opening,
            RandomPurpose.Shuffle => Shuffle,
            RandomPurpose.Order => Order,
            RandomPurpose.Choice => Choice,
            RandomPurpose.Public => Public,
            _ => throw MissingSource(),
        };
    }

    public sealed class Store
    {
        internal readonly Dictionary<Guid, GameRandom> ByPlayer = new();
        internal readonly object Lock = new();
        internal GameRandom? Default;
        internal bool RequireBinding;
        internal bool UsesPrivateSources { get; private set; }
        internal Dictionary<Player, SeatStreams>? PrivateSeats;
        internal HashSet<Player>? RunPlayers;
        private KeyedGameRandom? _start;
        private int? _startingIndex;

        internal void BindPrivate(PrivateGameRandomness randomness, IReadOnlyList<Player> players)
        {
            var seats = new Dictionary<Player, SeatStreams>(players.Count, ReferenceEqualityComparer.Instance);
            var publicStream = new GameRandom(randomness.GetStream(RandomPurpose.Public));
            for (var i = 0; i < players.Count; i++)
            {
                var seat = (uint)i;
                seats.Add(players[i], new SeatStreams(
                    new(randomness.GetStream(RandomPurpose.Opening, seat)),
                    new(randomness.GetStream(RandomPurpose.Shuffle, seat)),
                    new(randomness.GetStream(RandomPurpose.Order, seat)),
                    new(randomness.GetStream(RandomPurpose.Choice, seat)),
                    publicStream));
            }
            _start = randomness.GetStream(RandomPurpose.Start);
            PrivateSeats = seats;
            UsesPrivateSources = true;
            RequireBinding = true;
        }

        internal int PickStarter(int count)
        {
            lock (Lock)
                return _startingIndex ??= (_start ?? throw MissingSource()).Next(count);
        }

        internal void BindRun(IReadOnlyList<Player> players, GameRandom random)
        {
            lock (Lock)
            {
                if (UsesPrivateSources) throw MissingSource();
                if (RequireBinding)
                {
                    RunPlayers ??= new HashSet<Player>(ReferenceEqualityComparer.Instance);
                    RunPlayers.UnionWith(players);
                }
                else
                {
                    foreach (var player in players) ByPlayer[player.Id] = random;
                }
                Default = random;
            }
        }

        internal GameRandom GetDefault()
        {
            if (UsesPrivateSources || (RequireBinding && Default is null)) throw MissingSource();
            return Default ??= new GameRandom();
        }
    }

    private static readonly AmbientRegistryStore<Store> _ambient = new();
    private static Store Current => _ambient.Current;
    internal static bool RequiresPrivateSources => Current.UsesPrivateSources;
    internal static bool RequiresBinding => Current.RequireBinding;

    public static IDisposable PushScope() => PushScope(new Store());
    internal static IDisposable PushScope(Store store) => _ambient.Push(store);

    public static GameRandom Default
    {
        get { var store = Current; lock (store.Lock) return store.GetDefault(); }
    }

    public static void SetDefault(GameRandom random)
    {
        ArgumentNullException.ThrowIfNull(random);
        var store = Current;
        lock (store.Lock)
        {
            if (store.UsesPrivateSources) throw MissingSource();
            store.Default = random;
        }
    }

    public static void Set(Player player, GameRandom random)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(random);
        var store = Current;
        lock (store.Lock)
        {
            if (store.UsesPrivateSources) throw MissingSource();
            store.ByPlayer[player.Id] = random;
        }
    }

    internal static void BindRun(IReadOnlyList<Player> players, GameRandom random) => Current.BindRun(players, random);

    public static GameRandom Get(Player? player) => Resolve(player, null);
    internal static GameRandom ForOrder(Player? player, GameRandom? legacyOverride = null) =>
        Resolve(player, RandomPurpose.Order, legacyOverride);
    internal static GameRandom ForChoice(Player player) => Resolve(player, RandomPurpose.Choice);
    internal static GameRandom ForPublic(Player? player) => Resolve(player, RandomPurpose.Public);
    internal static bool FlipCoin(Player? player, Func<bool>? legacyOverride) =>
        legacyOverride is not null && !RequiresBinding && player?.Game is not { UsesPrivateRandomness: true }
            ? legacyOverride()
            : ForPublic(player).FlipCoin();
    internal static GameRandom ForLibrary(Player player, bool opening = false, GameRandom? legacyOverride = null) =>
        Resolve(player, opening ? RandomPurpose.Opening : RandomPurpose.Shuffle, legacyOverride);

    private static GameRandom Resolve(Player? player, RandomPurpose? purpose, GameRandom? legacyOverride = null)
    {
        var store = Current;
        if (player?.Game is { UsesPrivateRandomness: true } game &&
            !ReferenceEquals(store, game.Services.Registries.Randoms))
            throw MissingSource();

        lock (store.Lock)
        {
            if (store.UsesPrivateSources)
                return store.PrivateSeats is { } seats && player is not null && purpose is { } kind && seats.TryGetValue(player, out var sources)
                    ? sources.For(kind)
                    : throw MissingSource();

            if (store.RequireBinding)
                return (player is null || store.RunPlayers?.Contains(player) == true) && store.Default is { } bound
                    ? bound
                    : throw MissingSource();

            if (legacyOverride is not null) return legacyOverride;
            if (player is not null && store.ByPlayer.TryGetValue(player.Id, out var random)) return random;
            return store.GetDefault();
        }
    }

    private static InvalidOperationException MissingSource() => new("The game has no bound source for this random draw.");

    public static void Remove(Player player)
    {
        if (player is null) return;
        var store = Current;
        lock (store.Lock) { store.ByPlayer.Remove(player.Id); }
    }

    public static void Clear()
    {
        var store = Current;
        lock (store.Lock) { store.ByPlayer.Clear(); }
    }
}
