using System.Text;
using System.Text.Json;

namespace Majik.Core.Definitions.Storage;

/// <summary>The versioned definition text read from a bounded UTF-8 span.</summary>
internal static partial class DefinitionText
{
    internal static CardDefinition Read(ReadOnlySpan<byte> bytes, string classKey, string name) =>
        Read(bytes, classKey, name, DefinitionSchema.ForRead);

    internal static CardDefinition Read(ReadOnlySpan<byte> bytes, string classKey, string name, DefinitionSchema schema) =>
        (CardDefinition)ReadDocument(bytes, schema, typeof(CardDefinition), name, classKey)!;

    // A standalone test value can supply any root slot, so use the audited roster by default.
    internal static object? ReadValue(ReadOnlySpan<byte> bytes, Type slot, DefinitionSchema? schema = null) =>
        ReadDocument(bytes, schema ?? Schema, slot, slot.Name, null);

    private static object? ReadDocument(ReadOnlySpan<byte> bytes, DefinitionSchema schema, Type slot,
        string name, string? classKey)
    {
        var reader = new Reader(bytes, schema, name, classKey is not null);
        try { return reader.Document(slot, classKey); }
        catch (JsonException error) { throw reader.Problem($"expected valid JSON ({error.Message})", Offset(bytes, error)); }
        catch (InvalidOperationException error) { throw reader.Problem(error.Message); }
    }

    private static long Offset(ReadOnlySpan<byte> bytes, JsonException error)
    {
        long start = 0;
        for (var line = 0L; line < error.LineNumber && start < bytes.Length; line++)
        {
            var newline = bytes[(int)start..].IndexOf((byte)'\n');
            if (newline < 0)
                break;
            start += newline + 1;
        }
        return start + (error.BytePositionInLine ?? 0);
    }

    // A cursor and its diagnostic path belong to one invocation. No parsed value is shared here.
    private ref struct Reader(ReadOnlySpan<byte> bytes, DefinitionSchema schema, string name, bool hasEnvelope)
    {
        private Utf8JsonReader _json = new(bytes, new JsonReaderOptions { MaxDepth = 64 });
        private readonly List<(string? Name, int Index)> _path = new(16);

        internal object? Document(Type slot, string? classKey)
        {
            Next();
            if (hasEnvelope)
            {
                Require(JsonTokenType.StartObject, "a definition envelope");
                Header("version", "version"u8);
                if (_json.TokenType != JsonTokenType.Number || !_json.TryGetInt32(out var version) || version != Version)
                    throw Problem($"expected definition format version {Version}");
                Pop();
                Header("classKey", "classKey"u8);
                ExactString(classKey!);
                Pop();
                Header("name", "name"u8);
                ExactString(name);
                Pop();
                Header("definition", "definition"u8);
                Pop();
            }

            var value = Value(slot, allowsNull: !hasEnvelope && Nullable.GetUnderlyingType(slot) is not null);
            if (hasEnvelope)
            {
                if (value is CardDefinition definition && definition.Name != name)
                    throw Problem($"expected the definition's name to be '{name}'", member: "name");
                Next();
                Require(JsonTokenType.EndObject, "the end of the envelope");
            }
            if (_json.Read())
                throw Problem("expected the end of the document");
            return value;
        }

        private void Header(string key, ReadOnlySpan<byte> utf8)
        {
            _path.Add((key, 0));
            Next();
            if (_json.TokenType != JsonTokenType.PropertyName || !_json.ValueTextEquals(utf8))
                throw Problem($"expected the '{key}' member");
            Next();
        }

        private void ExactString(string expected)
        {
            if (_json.TokenType != JsonTokenType.String || !_json.ValueTextEquals(expected))
            {
                String(); // Preserve the diagnostic for non-strings and malformed string data.
                throw Problem($"expected '{expected}'");
            }
        }

        private object? Value(Type slot, bool allowsNull)
        {
            if (_json.TokenType == JsonTokenType.Null)
                return allowsNull ? null : throw Problem($"expected {Expected(slot)}");
            slot = Nullable.GetUnderlyingType(slot) ?? slot;
            if (slot == typeof(string))
                return String();
            if (slot == typeof(Guid))
            {
                ExactString("DefendingPlayer");
                return Guid.Empty;
            }
            if (slot == typeof(int) && _json.TokenType == JsonTokenType.Number && _json.TryGetInt32(out var number))
                return number;
            if (slot == typeof(long) && _json.TokenType == JsonTokenType.Number && _json.TryGetInt64(out var wide))
                return wide;
            if (slot == typeof(bool) && _json.TokenType is JsonTokenType.True or JsonTokenType.False)
                return _json.GetBoolean();
            if (slot.IsEnum)
                return ReadEnum(slot);
            if (DefinitionValues.IsScalar(slot))
                throw Problem($"expected {Expected(slot)}, got {_json.TokenType}");

            if (DefinitionValues.CollectionOf(slot) is { } collection)
                return Collection(collection);
            var wireType = _json.TokenType switch
            {
                JsonTokenType.String => typeof(string),
                JsonTokenType.Number => typeof(int),
                _ => null,
            };
            if (wireType is not null && schema.ScalarType(slot, wireType) is { } compact)
            {
                var shape = schema.Get(compact);
                var offset = _json.TokenStartIndex;
                var value = Value(wireType, allowsNull: false);
                return Construct(shape, [value], offset, [offset + 1]);
            }
            return ReadRecord(slot);
        }

        private static string Expected(Type slot) => (Nullable.GetUnderlyingType(slot) ?? slot) switch
        {
            var type when type == typeof(int) || type == typeof(long) => $"a whole number that fits {type.Name}",
            var type when type == typeof(bool) => "true or false",
            var type when type == typeof(string) => "a string",
            var type => $"a {type.Name} value",
        };

        private object ReadEnum(Type type)
        {
            var symbols = DefinitionValues.EnumOf(type);
            if (_json.TokenType != JsonTokenType.StartArray || !symbols.Flags)
                return EnumName(type, symbols).Value;

            var names = new HashSet<string>(StringComparer.Ordinal);
            while (NextItem(names.Count, JsonTokenType.EndArray))
            {
                var symbol = EnumName(type, symbols).Name;
                if (!names.Add(symbol))
                    throw Problem($"repeated {type.Name} flag '{symbol}'");
                Pop();
            }
            return names.Count == 0 ? Enum.ToObject(type, 0) : Enum.Parse(type, string.Join(", ", names));
        }

        private DefinitionValues.EnumSymbols.Symbol EnumName(Type type, DefinitionValues.EnumSymbols symbols)
        {
            if (_json.TokenType != JsonTokenType.String)
                throw Problem($"expected a named {type.Name} value, got {_json.TokenType}");
            if (symbols.Find(ref _json) is { } name)
                return name;
            var symbol = String();
            throw Problem($"expected a named {type.Name} value, got '{symbol}'"
                + DefinitionSchema.DidYouMean(symbol, Enum.GetNames(type)));
        }

        private object Collection(DefinitionValues.Collection collection)
        {
            if (collection.IsArray && _json.TokenType == JsonTokenType.String)
            {
                if (_json.ValueTextEquals(DefaultArray))
                    return collection.Collect(null);
                String(); // Preserve the diagnostic for malformed string data.
            }

            var components = collection.Components;
            if (_json.TokenType != JsonTokenType.StartArray)
                throw Problem($"expected a list of {components[0].Name}, got {_json.TokenType}");
            var items = new List<object?>();
            while (NextItem(items.Count, JsonTokenType.EndArray))
            {
                if (components.Length > 1 && items.Count >= components.Length)
                    throw Problem($"expected exactly {components.Length} items");
                var item = Value(components.Length == 1 ? components[0] : components[items.Count], allowsNull: false);
                if (collection.IsSet && items.Contains(item))
                    throw Problem("expected a distinct set item");
                items.Add(item);
                Pop();
            }
            if (components.Length > 1 && items.Count != components.Length)
                throw Problem($"expected exactly {components.Length} items");
            return collection.Collect(items);
        }

        private object ReadRecord(Type slot)
        {
            var offset = _json.TokenStartIndex;
            if (_json.TokenType == JsonTokenType.String)
            {
                var tagged = schema.Get(schema.Resolve(slot, ref _json));
                return Construct(tagged, tagged.Members.IsEmpty ? [] : new object?[tagged.Members.Length], offset, []);
            }

            if (_json.TokenType != JsonTokenType.StartObject)
                throw Problem($"expected an object or tag for {slot.Name}, got {_json.TokenType}");
            Next();
            Type type;
            if (_json.TokenType == JsonTokenType.PropertyName && _json.ValueTextEquals(TagMember))
            {
                Next();
                Require(JsonTokenType.String, "a string");
                type = schema.Resolve(slot, ref _json);
                Next();
            }
            else
                type = schema.IsRecord(slot) ? slot : throw Problem($"expected '{TagMember}' for {slot.Name}");

            var shape = schema.Get(type);
            var parts = shape.Members.IsEmpty ? [] : new object?[shape.Members.Length];
            Span<long> offsets = stackalloc long[parts.Length];
            offsets.Clear();
            while (_json.TokenType != JsonTokenType.EndObject)
            {
                Require(JsonTokenType.PropertyName, "a member name");
                var index = shape.TextMemberIndex(ref _json);
                if (index < 0)
                    throw Problem($"unknown member of {type.Name}; expected {string.Join(", ", shape.Members.Select(m => m.TextName))}",
                        member: _json.GetString());
                var member = shape.Members[index];
                _path.Add((member.TextName, 0));
                if (offsets[index] != 0)
                    throw Problem("repeated member");
                Next();
                offsets[index] = _json.TokenStartIndex + 1;
                parts[index] = Value(member.Type, member.AllowsNull);
                Pop();
                Next();
            }
            return Construct(shape, parts, offset, offsets);
        }

        private object Construct(DefinitionShape shape, scoped Span<object?> parts, long offset, scoped ReadOnlySpan<long> offsets)
        {
            for (var i = 0; i < parts.Length; i++)
            {
                if (!offsets.IsEmpty && offsets[i] != 0)
                    continue;
                var member = shape.Members[i];
                if (hasEnvelope && member.UsesCardName)
                    parts[i] = name;
                else if (!member.Optional)
                    throw Problem("expected a required member", member: member.TextName);
            }

            try { return shape.Construct(parts, offsets); }
            catch (Exception error)
            {
                // Any record's constructor runs here. Whatever it throws, the message names the card and the member.
                var index = error is ArgumentException argument ? shape.TextMemberIndex(argument.ParamName) : -1;
                throw Problem(error.Message, index >= 0 && !offsets.IsEmpty && offsets[index] != 0 ? offsets[index] - 1 : offset,
                    index >= 0 ? shape.Members[index].TextName : null, error);
            }
        }

        private bool NextItem(int index, JsonTokenType end)
        {
            _path.Add((null, index));
            Next();
            if (_json.TokenType != end)
                return true;
            Pop();
            return false;
        }

        private void Next()
        {
            if (!_json.Read())
                throw Problem("expected more JSON", _json.BytesConsumed);
        }

        private string String()
        {
            Require(JsonTokenType.String, "a string");
            return _json.GetString()!;
        }

        private void Require(JsonTokenType token, string expected)
        {
            if (_json.TokenType != token)
                throw Problem($"expected {expected}, got {_json.TokenType}");
        }

        private void Pop() => _path.RemoveAt(_path.Count - 1);

        internal FormatException Problem(string message, long? offset = null, string? member = null, Exception? cause = null)
        {
            var path = new StringBuilder();
            foreach (var (key, index) in _path)
                if (key is null)
                    path.Append('[').Append(index).Append(']');
                else
                    Append(key);
            if (member is not null)
                Append(member);
            return new($"{name}: {(path.Length == 0 ? "definition" : path)}, byte {offset ?? _json.TokenStartIndex}: {message}", cause);

            void Append(string segment)
            {
                if (path.Length > 0)
                    path.Append('.');
                path.Append(segment);
            }
        }
    }
}
