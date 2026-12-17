using System.Buffers.Binary;
using System.Diagnostics;
using System.Security.Cryptography;
using Majik.Core.Game;

namespace Majik.Core.Random;

internal enum RandomPurpose
{
    Ids, CopyIds,
    Seating, Start, Public, Deck,
    Opening, Shuffle, Order, Choice, Bot,
}

/// <summary>Trusted owner of the v2 game root. A game receives only its derived sources.</summary>
[DebuggerDisplay("PrivateGameRandomness")]
internal sealed class PrivateGameRandomness
{
    private const int KeySize = 32;

    [DebuggerBrowsable(DebuggerBrowsableState.Never)]
    private readonly byte[] _root;
    [DebuggerBrowsable(DebuggerBrowsableState.Never)]
    private readonly Dictionary<(RandomPurpose, uint?), KeyedGameRandom> _streams = new();
    [DebuggerBrowsable(DebuggerBrowsableState.Never)]
    private KeyedIdSource? _liveIds;
    [DebuggerBrowsable(DebuggerBrowsableState.Never)]
    private readonly Lock _sources = new();

    private PrivateGameRandomness(byte[] root) => _root = root;

    internal static PrivateGameRandomness Create() => new(RandomNumberGenerator.GetBytes(KeySize));

    internal static PrivateGameRandomness FromRoot(ReadOnlySpan<byte> root)
    {
        if (root.Length != KeySize)
            throw new ArgumentException("A game root must be 32 bytes.", nameof(root));
        return new(root.ToArray());
    }

    /// <summary>The secret root, in base64, for the trusted host's private save and nothing else (#6381).</summary>
    internal string ExportRoot() => Convert.ToBase64String(_root);

    /// <summary>Returns the same cursor for a purpose and original setup seat for this game.</summary>
    internal KeyedGameRandom GetStream(RandomPurpose purpose, uint? setupSeat = null)
    {
        if (purpose is RandomPurpose.Ids or RandomPurpose.CopyIds)
            throw new ArgumentException("An identity purpose requires an ID source.", nameof(purpose));

        lock (_sources)
        {
            var address = (purpose, setupSeat);
            if (!_streams.TryGetValue(address, out var stream))
            {
                stream = new KeyedGameRandom(DeriveKey(purpose, setupSeat));
                _streams.Add(address, stream);
            }
            return stream;
        }
    }

    /// <summary>The one cursor of the live game's IDs.</summary>
    internal KeyedIdSource GetIds()
    {
        lock (_sources)
        {
            return _liveIds ??= new(DeriveKey(RandomPurpose.Ids, null));
        }
    }

    /// <summary>The IDs of one trusted copy of the game. Every copy has its own cursor from the start, so the
    /// IDs of a copy do not depend on how many were made before it, and it never holds the live ID key.</summary>
    internal KeyedIdSource NewCopyIds() => new(DeriveKey(RandomPurpose.CopyIds, null), copy: true);

    private byte[] DeriveKey(RandomPurpose purpose, uint? setupSeat)
    {
        ReadOnlySpan<byte> label = purpose switch
        {
            RandomPurpose.Ids => "ids"u8,
            RandomPurpose.Seating => "seating"u8,
            RandomPurpose.Start => "start"u8,
            RandomPurpose.Opening => "opening/"u8,
            RandomPurpose.Shuffle => "shuffle/"u8,
            RandomPurpose.Order => "order/"u8,
            RandomPurpose.Choice => "choice/"u8,
            RandomPurpose.Public => "public"u8,
            RandomPurpose.Bot => "bot/"u8,
            RandomPurpose.CopyIds => "copy-ids"u8,
            RandomPurpose.Deck => "deck"u8,
            _ => throw new ArgumentOutOfRangeException(nameof(purpose)),
        };
        if ((label[^1] == (byte)'/') != setupSeat.HasValue)
            throw new ArgumentException("Setup seat presence must match the random purpose.", nameof(setupSeat));

        Span<byte> info = stackalloc byte[label.Length + (setupSeat.HasValue ? sizeof(uint) : 0)];
        label.CopyTo(info);
        if (setupSeat is uint seat)
            BinaryPrimitives.WriteUInt32LittleEndian(info[label.Length..], seat);

        var key = new byte[KeySize];
        HKDF.DeriveKey(HashAlgorithmName.SHA256, _root, key, "Majik/game/v2"u8, info);
        return key;
    }

    public override string ToString() => nameof(PrivateGameRandomness);
}
