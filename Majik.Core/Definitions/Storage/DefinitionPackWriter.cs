using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Majik.Core.Definitions.Storage;

/// <summary>
/// Version 2 starts with MJDP, four little-endian Int32s (version, count, length, index end)
/// and a SHA-256 checksum of the header and index, excluding the checksum field.
/// Each row holds the absolute name offset, name and class key lengths, absolute text offset, text length
/// and the first eight bytes of the text's SHA-256, so that the index vouches for every text as well.
/// The rows are followed by adjoining UTF-8 name/class key pairs and then adjoining minified JSON texts.
/// </summary>
internal static class DefinitionPackWriter
{
    internal static ReadOnlySpan<byte> Magic => "MJDP"u8;
    internal const int FormatVersion = 2, ChecksumOffset = 20, ChecksumSize = 32,
        HeaderSize = ChecksumOffset + ChecksumSize, TextChecksumOffset = 20, TextChecksumSize = 8,
        RowSize = TextChecksumOffset + TextChecksumSize;
    internal sealed record Input(string ClassKey, string Name, byte[] Text);

    private sealed record Entry(byte[] Name, byte[] Key, byte[] Text, int Length);

    internal static byte[] Write(IEnumerable<Input> definitions)
    {
        var names = new Dictionary<string, Input>(StringComparer.Ordinal);
        var classKeys = new Dictionary<string, Input>(StringComparer.OrdinalIgnoreCase);
        var entries = new List<Entry>();
        var utf8 = new UTF8Encoding(false, true);
        var indexEnd = HeaderSize;
        var payloadLength = 0;
        foreach (var input in definitions)
        {
            CheckText(input);
            if (names.TryGetValue(input.Name, out var sameName))
                throw Duplicate("name", input, sameName);
            if (classKeys.TryGetValue(input.ClassKey, out var sameKey))
                throw Duplicate("class key", input, sameKey);
            names.Add(input.Name, input);
            classKeys.Add(input.ClassKey, input);
            var name = utf8.GetBytes(input.Name);
            var key = utf8.GetBytes(input.ClassKey);
            var text = Minify(input.Text, out var length);
            entries.Add(new(name, key, text, length));
            indexEnd = checked(indexEnd + RowSize + name.Length + key.Length);
            payloadLength = checked(payloadLength + length);
        }

        entries.Sort((a, b) => a.Name.AsSpan().SequenceCompareTo(b.Name));
        var result = new byte[checked(indexEnd + payloadLength)];
        Magic.CopyTo(result);
        Put(4, FormatVersion);
        Put(8, entries.Count);
        Put(12, result.Length);
        Put(16, indexEnd);
        var row = HeaderSize;
        var identity = HeaderSize + entries.Count * RowSize;
        var payload = indexEnd;
        foreach (var entry in entries)
        {
            Put(row, identity);
            Put(row + 4, entry.Name.Length);
            Put(row + 8, entry.Key.Length);
            Put(row + 12, payload);
            Put(row + 16, entry.Length);
            ComputeTextChecksum(entry.Text.AsSpan(0, entry.Length), result.AsSpan(row + TextChecksumOffset, TextChecksumSize));
            entry.Name.CopyTo(result, identity);
            identity += entry.Name.Length;
            entry.Key.CopyTo(result, identity);
            identity += entry.Key.Length;
            entry.Text.AsSpan(0, entry.Length).CopyTo(result.AsSpan(payload));
            payload += entry.Length;
            row += RowSize;
        }
        ComputeIndexChecksum(result.AsSpan(0, indexEnd), result.AsSpan(ChecksumOffset, ChecksumSize));
        return result;

        void Put(int offset, int value) => BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(offset), value);
    }

    internal static void ComputeIndexChecksum(ReadOnlySpan<byte> index, Span<byte> checksum)
    {
        if (index.Length == HeaderSize)
        {
            SHA256.HashData(index[..ChecksumOffset], checksum);
            return;
        }

        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(index[..ChecksumOffset]);
        hash.AppendData(index[HeaderSize..]);
        hash.GetHashAndReset(checksum);
    }

    internal static void ComputeTextChecksum(ReadOnlySpan<byte> text, Span<byte> checksum)
    {
        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(text, hash);
        hash[..TextChecksumSize].CopyTo(checksum);
    }

    private static FormatException Duplicate(string part, Input input, Input other) =>
        new($"Definition pack: duplicate {part} for '{input.Name}' ({input.ClassKey}) and '{other.Name}' ({other.ClassKey}).");

    internal static void CheckText(Input input)
    {
        var json = new Utf8JsonReader(input.Text);
        try
        {
            if (!json.Read() || json.TokenType != JsonTokenType.StartObject)
                throw Problem(input, "$", json.TokenStartIndex, "expected a definition envelope");
            Header(ref json, input, "version");
            if (json.TokenType != JsonTokenType.Number || !json.TryGetInt32(out var version) || version != 1)
                throw Problem(input, "$.version", json.TokenStartIndex, "expected text version 1");
            var (key, keyOffset) = Identity(ref json, input, "classKey");
            var (name, nameOffset) = Identity(ref json, input, "name");
            if (input.ClassKey.Length == 0 || key != input.ClassKey)
                throw WrongIdentity(input, "classKey", keyOffset, name, key, input.ClassKey.Length == 0);
            if (input.Name.Length == 0 || name != input.Name)
                throw WrongIdentity(input, "name", nameOffset, name, key, input.Name.Length == 0);
            Header(ref json, input, "definition");
            if (json.TokenType != JsonTokenType.StartObject)
                throw Problem(input, "$.definition", json.TokenStartIndex, "expected an object");
            json.Skip();
            if (!json.Read() || json.TokenType != JsonTokenType.EndObject || json.Read())
                throw Problem(input, "$", json.TokenStartIndex, "expected the end of the definition envelope");
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            throw Problem(input, "$", json.BytesConsumed, $"expected valid JSON ({error.Message})");
        }
    }

    private static void Header(ref Utf8JsonReader json, Input input, string member)
    {
        if (!json.Read() || json.TokenType != JsonTokenType.PropertyName || !json.ValueTextEquals(member) || !json.Read())
            throw Problem(input, "$." + member, json.TokenStartIndex, $"expected the '{member}' member");
    }

    private static (string Value, long Offset) Identity(ref Utf8JsonReader json, Input input, string member)
    {
        Header(ref json, input, member);
        if (json.TokenType != JsonTokenType.String)
            throw Problem(input, "$." + member, json.TokenStartIndex, $"expected a string, got {json.TokenType}");
        return (json.GetString()!, json.TokenStartIndex);
    }

    private static FormatException WrongIdentity(Input input, string member, long offset, string name, string key, bool empty) =>
        Problem(input, "$." + member, offset, empty
            ? $"expected a nonempty {member}, got an empty input for '{name}' ({key})"
            : $"expected '{input.Name}' ({input.ClassKey}), got '{name}' ({key})");

    private static FormatException Problem(Input input, string path, long offset, string message) =>
        new($"'{input.Name}' ({input.ClassKey}): {path}, byte {offset}: {message}.");

    private static byte[] Minify(ReadOnlySpan<byte> text, out int length)
    {
        var result = new byte[text.Length];
        var inString = false;
        var escaped = false;
        length = 0;
        foreach (var value in text)
        {
            if (!inString && value is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
                continue;
            result[length++] = value;
            if (!escaped && value == '"')
                inString = !inString;
            escaped = inString && !escaped && value == '\\';
        }
        return result;
    }
}
