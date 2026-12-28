using System.Buffers;
using System.Buffers.Binary;
using System.Text;
using static Majik.Core.Definitions.Storage.DefinitionPackWriter;

namespace Majik.Core.Definitions.Storage;

/// <summary>A validated index with one independently published definition or failure per row.</summary>
internal sealed class DefinitionPack
{
    private readonly ReadOnlyMemory<byte> _index;
    private readonly ReadOnlyMemory<byte> _block;
    private readonly Func<UnmanagedMemoryStream>? _openResource;
    private readonly Lazy<CardDefinition>?[] _definitions;

    private DefinitionPack(ReadOnlyMemory<byte> index, int length, int count,
        ReadOnlyMemory<byte> block, Func<UnmanagedMemoryStream>? openResource)
    {
        ValidateIndex(index.Span, length, count);
        _index = index;
        _block = block;
        _openResource = openResource;
        _definitions = new Lazy<CardDefinition>?[count];
    }

    internal int Count => _definitions.Length;

    /// <summary>Use the supplied bytes in place. The caller keeps them unchanged.</summary>
    internal static DefinitionPack Open(ReadOnlyMemory<byte> block)
    {
        var (count, indexEnd) = CheckHeader(block.Span, block.Length);
        return new(block[..indexEnd], block.Length, count, block, null);
    }

    /// <summary>
    /// Each call to openResource returns a new view of the same read-only mapped resource.
    /// Copy its index once for span access and use independent cursors for concurrent first reads.
    /// </summary>
    internal static DefinitionPack Open(Func<UnmanagedMemoryStream> openResource)
    {
        ArgumentNullException.ThrowIfNull(openResource);
        using var resource = openResource();
        var length = resource.Length;
        Span<byte> header = stackalloc byte[(int)Math.Min(HeaderSize, length)];
        resource.Position = 0;
        resource.ReadExactly(header);
        var (count, indexEnd) = CheckHeader(header, length);
        var index = new byte[indexEnd];
        header.CopyTo(index);
        resource.ReadExactly(index.AsSpan(HeaderSize));
        return new(index, (int)length, count, default, openResource);
    }

    internal IEnumerable<(string Name, string ClassKey)> Entries()
    {
        for (var i = 0; i < Count; i++)
        {
            var row = ReadRow(_index.Span, i);
            yield return (Encoding.UTF8.GetString(row.Name(_index.Span)), ReadKey(row));
        }
    }

    internal CardDefinition? Find(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var low = 0;
        var high = Count - 1;
        while (low <= high)
        {
            var middle = low + (high - low) / 2;
            var row = ReadRow(_index.Span, middle);
            var comparison = CompareName(name, row.Name(_index.Span));
            if (comparison == 0)
                return (Volatile.Read(ref _definitions[middle]) ?? Publish(middle, row, name)).Value;
            if (comparison < 0)
                high = middle - 1;
            else
                low = middle + 1;
        }
        return null;
    }

    // UTF-8 byte order is Unicode scalar order. Compare without encoding/allocating the lookup string.
    private static int CompareName(ReadOnlySpan<char> name, ReadOnlySpan<byte> utf8)
    {
        while (!name.IsEmpty && !utf8.IsEmpty)
        {
            if (Rune.DecodeFromUtf16(name, out var left, out var chars) != OperationStatus.Done)
                return -1;
            Rune.DecodeFromUtf8(utf8, out var right, out var bytes);
            if (left != right)
                return left.Value - right.Value;
            name = name[chars..];
            utf8 = utf8[bytes..];
        }
        return name.Length - utf8.Length;
    }

    private Lazy<CardDefinition> Publish(int index, Row row, string name)
    {
        // Only evaluate the Lazy that won the slot. ExecutionAndPublication also caches the exception.
        var candidate = new Lazy<CardDefinition>(() => Read(row, name));
        return Interlocked.CompareExchange(ref _definitions[index], candidate, null) ?? candidate;
    }

    private string ReadKey(Row row) => Encoding.UTF8.GetString(_index.Span.Slice(row.NameOffset + row.NameLength, row.KeyLength));

    private CardDefinition Read(Row row, string name)
    {
        var key = ReadKey(row);
        if (_openResource is null)
            return DefinitionText.Read(_block.Span.Slice(row.TextOffset, row.TextLength), key, name);

        var rented = ArrayPool<byte>.Shared.Rent(row.TextLength);
        try
        {
            var text = rented.AsSpan(0, row.TextLength);
            using (var resource = _openResource())
            {
                resource.Position = row.TextOffset;
                resource.ReadExactly(text);
            }
            return DefinitionText.Read(text, key, name);
        }
        catch (Exception error) when (error is IOException or ObjectDisposedException)
        {
            // The slot keeps this failure for the life of the pack, so it names the card and not only the stream.
            throw new FormatException($"{name}: text, byte {row.TextOffset}: " +
                $"expected {row.TextLength} readable bytes ({error.Message})", error);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    private static (int Count, int IndexEnd) CheckHeader(ReadOnlySpan<byte> bytes, long length)
    {
        if (bytes.Length < HeaderSize)
            throw Problem("header", 0, $"expected {HeaderSize} bytes, got {bytes.Length}");
        if (!bytes[..4].SequenceEqual(Magic))
            throw Problem("header.magic", 0, $"expected {Convert.ToHexString(Magic)}, got {Convert.ToHexString(bytes[..4])}");
        var version = Word(bytes, 4);
        var count = Word(bytes, 8);
        var total = Word(bytes, 12);
        var indexEnd = Word(bytes, 16);
        if (version != FormatVersion)
            throw Problem("header.version", 4, $"expected {FormatVersion}, got {version}");
        if (count < 0 || count > Math.Max(0L, (total - (long)HeaderSize) / RowSize))
            throw Problem("header.count", 8, $"expected a count fitting in {total} bytes, got {count}");
        var rowsEnd = HeaderSize + count * RowSize;
        if (indexEnd < rowsEnd || indexEnd > length)
            throw Problem("header.index", 16, $"expected the end in [{rowsEnd}, {length}], got {indexEnd}");
        if (total != length)
            throw Problem("header.length", 12, $"expected {total} bytes, got {length}");
        return (count, indexEnd);
    }

    private static void ValidateIndex(ReadOnlySpan<byte> index, int length, int count)
    {
        var identity = HeaderSize + count * RowSize;
        var payload = index.Length;
        ReadOnlySpan<byte> previous = default;
        var utf8 = new UTF8Encoding(false, true);
        for (var i = 0; i < count; i++)
        {
            var offset = HeaderSize + i * RowSize;
            var row = ReadRow(index, i);
            if (row.NameOffset != identity || row.NameLength <= 0 || row.NameLength > index.Length - identity
                || row.KeyLength <= 0 || row.KeyLength > index.Length - identity - row.NameLength)
                throw Problem($"index[{i}].identity", offset,
                    $"expected a nonempty name and class key from {identity} within {index.Length}, " +
                    $"got offset {row.NameOffset}, lengths {row.NameLength} and {row.KeyLength}");

            var name = row.Name(index);
            CheckUtf8(utf8, name, i, "name", identity);
            CheckUtf8(utf8, index.Slice(identity + row.NameLength, row.KeyLength),
                i, "classKey", identity + row.NameLength);
            var order = previous.SequenceCompareTo(name);
            if (order >= 0)
                throw Problem($"index[{i}].name", identity,
                    $"expected a name after '{Encoding.UTF8.GetString(previous)}' in UTF-8 order, " +
                    $"got {(order == 0 ? "duplicate " : "")}'{Encoding.UTF8.GetString(name)}'");
            if (row.TextOffset != payload || row.TextLength <= 0 || row.TextLength > length - payload)
                throw Problem($"index[{i}].text", offset + 12, $"'{Encoding.UTF8.GetString(name)}': " +
                    $"expected a nonempty text from {payload} within {length}, got offset {row.TextOffset}, length {row.TextLength}");
            identity += row.NameLength + row.KeyLength;
            payload += row.TextLength;
            previous = name;
        }
        if (identity != index.Length || payload != length)
            throw Problem("index", identity, $"expected index and text to end at {index.Length} and {length}, got {identity} and {payload}");
    }

    private static void CheckUtf8(Encoding encoding, ReadOnlySpan<byte> bytes, int row, string field, int offset)
    {
        try { encoding.GetCharCount(bytes); }
        catch (DecoderFallbackException error)
        {
            throw Problem($"index[{row}].{field}", offset + error.Index, $"expected valid UTF-8, got {error.Message}");
        }
    }

    private static FormatException Problem(string path, int offset, string message) =>
        new($"Definition pack: {path}, byte {offset}: {message}.");

    private static int Word(ReadOnlySpan<byte> bytes, int offset) => BinaryPrimitives.ReadInt32LittleEndian(bytes[offset..]);

    private static Row ReadRow(ReadOnlySpan<byte> bytes, int i)
    {
        var at = HeaderSize + i * RowSize;
        return new(Word(bytes, at), Word(bytes, at + 4), Word(bytes, at + 8), Word(bytes, at + 12), Word(bytes, at + 16));
    }

    private readonly record struct Row(int NameOffset, int NameLength, int KeyLength, int TextOffset, int TextLength)
    {
        internal ReadOnlySpan<byte> Name(ReadOnlySpan<byte> index) => index.Slice(NameOffset, NameLength);
    }
}
