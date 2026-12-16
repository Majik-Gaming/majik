using System.Buffers.Binary;
using System.Diagnostics;
using System.Security.Cryptography;

namespace Majik.Core.Random;

/// <summary>One v2 random stream, advanced by its owner on the game flow.</summary>
[DebuggerDisplay("KeyedGameRandom")]
internal sealed class KeyedGameRandom(byte[] key)
{
    [DebuggerBrowsable(DebuggerBrowsableState.Never)]
    private readonly byte[] _key = key;
    [DebuggerBrowsable(DebuggerBrowsableState.Never)]
    private readonly byte[] _block = new byte[32];
    [DebuggerBrowsable(DebuggerBrowsableState.Never)]
    private int _offset = 32;
    [DebuggerBrowsable(DebuggerBrowsableState.Never)]
    private ulong _nextBlock;

    internal int Next(int maxExclusive) => Next(0, maxExclusive);

    internal int Next(int minInclusive, int maxExclusive)
    {
        var width = (long)maxExclusive - minInclusive;
        if (width < 0)
            throw new ArgumentOutOfRangeException(nameof(maxExclusive));
        return (int)(minInclusive + (long)Below((uint)width));
    }

    internal bool FlipCoin() => Next(2) == 0;

    internal int RollDie(int sides)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(sides, 1);
        return Next(sides) + 1;
    }

    internal void Shuffle<T>(IList<T> list)
    {
        ArgumentNullException.ThrowIfNull(list);
        for (int i = list.Count - 1; i > 0; i--)
        {
            var j = Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }
    }

    private uint Below(uint width)
    {
        if (width <= 1)
            return 0;

        // Only accept complete buckets of 'width' out of all 2^32 words.
        const ulong wordCount = 1UL << 32;
        ulong limit = wordCount - wordCount % width;
        uint word = NextWord();
        while (word >= limit)
            word = NextWord();
        return word % width;
    }

    private uint NextWord()
    {
        if (_offset == _block.Length)
        {
            Span<byte> input = stackalloc byte[sizeof(ulong)];
            BinaryPrimitives.WriteUInt64LittleEndian(input, _nextBlock);
            _nextBlock = checked(_nextBlock + 1);
            HMACSHA256.HashData(_key, input, _block);
            _offset = 0;
        }

        var word = BinaryPrimitives.ReadUInt32LittleEndian(_block.AsSpan(_offset));
        _offset += sizeof(uint);
        return word;
    }

    public override string ToString() => nameof(KeyedGameRandom);
}
