namespace Majik.Core.Random;

/// <summary>A source used for bounded draws and shuffles. Integer-seeded games retain their
/// System.Random sequence. Private games bind one keyed view for each purpose.</summary>
public sealed class GameRandom
{
    private readonly System.Random? _rng;
    private readonly KeyedGameRandom? _keyed;
    private readonly int _seed;

    /// <summary>Whether anything was drawn: a source used before a game starts cannot be made again from its
    /// seed (#6381).</summary>
    internal bool HasDrawn { get; private set; }

    public int Seed => _rng is not null ? _seed :
        throw new InvalidOperationException("This random source has no integer seed.");

    internal GameRandom(KeyedGameRandom keyed) => _keyed = keyed;

    internal static int SeededFirstPlayer(int seed, int seats) => new GameRandom(seed).Next(seats);

    internal static GameRandom Legacy(int? seed = null) => new(seed);

    public GameRandom(int? seed = null)
    {
        _seed = seed ?? System.Random.Shared.Next();
        _rng = new System.Random(_seed);
    }

    /// <summary>Uniform integer in [0, maxExclusive).</summary>
    public int Next(int maxExclusive)
    {
        HasDrawn = true;
        return _keyed?.Next(maxExclusive) ?? _rng!.Next(maxExclusive);
    }

    /// <summary>Uniform integer in [minInclusive, maxExclusive).</summary>
    public int Next(int minInclusive, int maxExclusive)
    {
        HasDrawn = true;
        return _keyed?.Next(minInclusive, maxExclusive) ?? _rng!.Next(minInclusive, maxExclusive);
    }

    /// <summary>Coin flip: true/false 50/50.</summary>
    public bool FlipCoin() => Next(2) == 0;

    /// <summary>N-sided die: 1..N inclusive.</summary>
    public int RollDie(int sides)
    {
        if (sides < 1) throw new ArgumentOutOfRangeException(nameof(sides));
        HasDrawn = true;
        return _keyed?.RollDie(sides) ?? _rng!.Next(1, sides + 1);
    }

    /// <summary>Fisher-Yates shuffle of the given list (mutates in place).</summary>
    public void Shuffle<T>(IList<T> list) => Shuffle(list, start: 0);

    /// <summary>Shuffle only the suffix beginning at <paramref name="start"/>.</summary>
    internal void Shuffle<T>(IList<T> list, int start)
    {
        if (list == null) throw new ArgumentNullException(nameof(list));
        for (var i = list.Count - 1; i > start; i--)
        {
            var j = start + Next(i - start + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }
}
