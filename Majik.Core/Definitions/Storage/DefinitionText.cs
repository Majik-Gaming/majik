using System.Text;
using System.Text.Json;

namespace Majik.Core.Definitions.Storage;

/// <summary>The versioned definition text read from a bounded UTF-8 span.</summary>
internal static partial class DefinitionText
{
    internal static CardDefinition Read(ReadOnlySpan<byte> bytes, string classKey, string name) =>
        (CardDefinition)ReadDocument(bytes, Schema, typeof(CardDefinition), name, classKey)!;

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
                Header("version");
                if (_json.TokenType != JsonTokenType.Number || !_json.TryGetInt32(out var version) || version != Version)
                    throw Problem($"expected definition format version {Version}");
                Pop();
                Header("classKey");
                ExactString(classKey!);
                Pop();
                Header("name");
                ExactString(name);
                Pop();
                Header("definition");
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

        private void Header(string key)
        {
            _path.Add((key, 0));
            Next();
            if (_json.TokenType != JsonTokenType.PropertyName || !_json.ValueTextEquals(key))
                throw Problem($"expected the '{key}' member");
            Next();
        }

        private void ExactString(string expected)
        {
            if (String() != expected)
                throw Problem($"expected '{expected}'");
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

            if (DefinitionValues.Components(slot) is { } components)
                return Collection(slot, components);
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
                return Construct(shape, new() { [shape.Scalar!.Name] = value }, offset, null);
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
            if (_json.TokenType != JsonTokenType.StartArray || !type.IsDefined(typeof(FlagsAttribute), false))
                return Enum.Parse(type, EnumName(type));

            var names = new HashSet<string>(StringComparer.Ordinal);
            while (NextItem(names.Count, JsonTokenType.EndArray))
            {
                var symbol = EnumName(type);
                if (!names.Add(symbol))
                    throw Problem($"repeated {type.Name} flag '{symbol}'");
                Pop();
            }
            return names.Count == 0 ? Enum.ToObject(type, 0) : Enum.Parse(type, string.Join(", ", names));
        }

        private string EnumName(Type type)
        {
            Require(JsonTokenType.String, $"a named {type.Name} value");
            var symbol = String();
            return Enum.IsDefined(type, symbol) ? symbol
                : throw Problem($"expected a named {type.Name} value, got '{symbol}'"
                    + DefinitionSchema.DidYouMean(symbol, Enum.GetNames(type)));
        }

        private object Collection(Type type, Type[] components)
        {
            if (type.GetGenericTypeDefinition() == typeof(System.Collections.Immutable.ImmutableArray<>)
                && _json.TokenType == JsonTokenType.String && String() == DefaultArray)
                return DefinitionValues.Collect(type, null);

            Require(JsonTokenType.StartArray, $"a list of {components[0].Name}");
            var items = new List<object?>();
            var set = type.GetGenericTypeDefinition() == typeof(System.Collections.Immutable.ImmutableHashSet<>);
            while (NextItem(items.Count, JsonTokenType.EndArray))
            {
                if (components.Length > 1 && items.Count >= components.Length)
                    throw Problem($"expected exactly {components.Length} items");
                var item = Value(components.Length == 1 ? components[0] : components[items.Count], allowsNull: false);
                if (set && items.Contains(item))
                    throw Problem("expected a distinct set item");
                items.Add(item);
                Pop();
            }
            if (components.Length > 1 && items.Count != components.Length)
                throw Problem($"expected exactly {components.Length} items");
            return DefinitionValues.Collect(type, items.ToArray());
        }

        private object ReadRecord(Type slot)
        {
            var offset = _json.TokenStartIndex;
            if (_json.TokenType == JsonTokenType.String)
                return Construct(schema.Get(schema.Resolve(slot, String())), new(), offset, null);

            Require(JsonTokenType.StartObject, $"an object or tag for {slot.Name}");
            Next();
            Type type;
            if (_json.TokenType == JsonTokenType.PropertyName && _json.ValueTextEquals(TagMember))
            {
                Next();
                type = schema.Resolve(slot, String());
                Next();
            }
            else
                type = schema.IsRecord(slot) ? slot : throw Problem($"expected '{TagMember}' for {slot.Name}");

            var shape = schema.Get(type);
            var parts = new Dictionary<string, object?>(shape.Members.Length, StringComparer.Ordinal);
            var offsets = new long[shape.Members.Length];
            while (_json.TokenType != JsonTokenType.EndObject)
            {
                Require(JsonTokenType.PropertyName, "a member name");
                var key = _json.GetString()!;
                _path.Add((key, 0));
                var index = shape.TextMemberIndex(key);
                if (index < 0)
                    throw Problem($"unknown member of {type.Name}; expected {string.Join(", ", shape.Members.Select(m => m.TextName))}");
                var member = shape.Members[index];
                if (!parts.TryAdd(member.Name, null))
                    throw Problem("repeated member");
                Next();
                offsets[index] = _json.TokenStartIndex;
                parts[member.Name] = Value(member.Type, member.AllowsNull);
                Pop();
                Next();
            }
            return Construct(shape, parts, offset, offsets);
        }

        private object Construct(DefinitionShape shape, Dictionary<string, object?> parts, long offset, long[]? offsets)
        {
            foreach (var member in shape.Members)
            {
                if (parts.ContainsKey(member.Name))
                    continue;
                if (hasEnvelope && member.UsesCardName)
                    parts.Add(member.Name, name);
                else if (!member.Optional)
                    throw Problem("expected a required member", member: member.TextName);
            }

            try { return shape.Construct(parts); }
            catch (Exception error)
            {
                // Any record's constructor runs here. Whatever it throws, the message names the card and the member.
                var index = error is ArgumentException argument ? shape.TextMemberIndex(argument.ParamName) : -1;
                throw Problem(error.Message, index >= 0 && offsets?[index] is > 0 ? offsets[index] : offset,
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
