using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Reflection;
using System.Reflection.Metadata;
using System.Text.Json;
using Majik.Core.ValueObjects;
using Majik.Core.Definitions.Metadata;

namespace Majik.Core.Definitions.Storage;

/// <summary>Definition shapes bind on demand. The writer and roster guards also audit the full type set.</summary>
internal sealed class DefinitionSchema
{
    private static readonly Assembly EngineAssembly = typeof(CardDefinition).Assembly;
    private static readonly Lazy<DefinitionSchema> Engine = new(() => new(EngineAssembly.GetTypes()));
    private static readonly Lazy<DefinitionSchema> Reader = new(static () => new());
    // Most variants live with their slot or with the definitions. For the others, every namespace of the engine is tried.
    private static readonly string Home = typeof(CardDefinition).Namespace!;
    private static readonly Lazy<string[]> Namespaces = new(ReadNamespaces);

    private sealed record ReadTag(byte[] Name, Type Type);
    private readonly FrozenSet<Type>? _types;
    private readonly ConcurrentDictionary<Type, Lazy<DefinitionShape>> _shapes = new();
    private readonly ConcurrentDictionary<Type, DefinitionValues.Collection> _collections = new();
    private readonly ConcurrentDictionary<Type, DefinitionValues.EnumSymbols> _symbols = new();
    private readonly ConcurrentDictionary<Type, Lazy<FrozenDictionary<string, Type>>> _tags = new();
    private readonly ConcurrentDictionary<(Type Slot, Type Wire), Type> _scalarTypes = new();
    private readonly ConcurrentDictionary<(Type Slot, int Hash), ReadTag> _readTags = new();

    internal static DefinitionSchema Shared => Engine.Value;
    internal static DefinitionSchema ForRead => Reader.Value;
    internal FrozenSet<Type> Types => _types ?? throw new InvalidOperationException("This schema binds definitions on demand.");

    /// <summary>The audited type set, for the writer and the guards. A reader's schema binds what a text uses.</summary>
    internal bool IsFull => _types is not null;

    internal DefinitionSchema() { }

    internal DefinitionSchema(IEnumerable<Type> source)
    {
        var candidates = source.Where(t => !t.ContainsGenericParameters).ToHashSet();
        var types = new HashSet<Type>();
        Visit(typeof(IDefinitionData));
        _types = types.ToFrozenSet();

        void Visit(Type type)
        {
            if (DefinitionValues.IsScalar(type))
            {
                if (!type.IsEnum || candidates.Contains(type))
                    types.Add(type);
                return;
            }
            if (DefinitionValues.Components(type) is { } components)
            {
                foreach (var component in components)
                    Visit(component);
                if (components.All(types.Contains))
                    types.Add(type);
                return;
            }
            if ((type != typeof(IDefinitionData) && (!candidates.Contains(type) || !IsData(type))) || !types.Add(type))
                return;
            if (type.IsAbstract || type.IsInterface)
            {
                foreach (var variant in candidates.Where(type.IsAssignableFrom))
                    Visit(variant);
                return;
            }
            foreach (var member in DefinitionShape.StoredMembers(type))
                Visit(member.Type);
        }
    }

    private static bool IsData(Type type)
    {
        if (type.IsDefined(typeof(DefinitionRuntimeOnlyAttribute), inherit: false))
            return false;
        return typeof(IDefinitionData).IsAssignableFrom(type) || type == typeof(ManaCost) || type.IsValueType
            || type.GetMethod("<Clone>$", BindingFlags.Instance | BindingFlags.Public) is not null;
    }

    internal DefinitionShape Get(Type type)
    {
        if (_shapes.TryGetValue(type, out var shape))
            return shape.Value;
        if (!IsRecord(type))
            throw Error(type, "this type is outside the definition record set");
        return _shapes.GetOrAdd(type, static (t, schema) => new(() => DefinitionShape.Bind(schema, t)), this).Value;
    }

    internal DefinitionValues.Collection? CollectionOf(Type type) => type.IsGenericType
        && _collections.GetOrAdd(type, static t => new(t)) is { Collector: not null } collection ? collection : null;

    internal DefinitionValues.EnumSymbols EnumOf(Type type) => _symbols.GetOrAdd(type, static t => new(t));

    internal bool Contains(Type type)
    {
        if (_types is not null)
            return _types.Contains(type);
        if (DefinitionValues.IsScalar(type))
            return !type.IsEnum || type.Assembly == EngineAssembly;
        if (DefinitionValues.Components(type) is { } components)
            return components.All(Contains);
        return type.Assembly == EngineAssembly && !type.IsGenericType && IsData(type);
    }

    internal bool IsRecord(Type type) => _shapes.ContainsKey(type) || !type.IsAbstract && !type.IsInterface
        && !DefinitionValues.IsScalar(type) && DefinitionValues.Components(type) is null && Contains(type);

    internal static string Tag(Type type) => (type.Namespace is { } ns ? type.FullName![(ns.Length + 1)..] : type.FullName!)
        .Replace('+', '.');

    internal static string Tag(Type slot, Type type)
    {
        var tag = Tag(type);
        var prefix = Tag(slot) + ".";
        return tag.StartsWith(prefix, StringComparison.Ordinal) ? tag[prefix.Length..] : tag;
    }

    internal Type? ScalarType(Type slot, Type wire)
    {
        // A string in a polymorphic slot is a tag, and a number can identify one nested scalar.
        var type = _scalarTypes.GetOrAdd((slot, wire), static (key, schema) => schema.FindScalar(key.Slot, key.Wire), this);
        return type == typeof(void) ? null : type;
    }

    private Type FindScalar(Type slot, Type wire)
    {
        if (wire == typeof(string))
            return IsRecord(slot) && Get(slot).Scalar?.Type == wire ? slot : typeof(void);
        var candidates = _types is not null
            ? _types.Where(t => t == slot || t.DeclaringType == slot)
            : slot.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic).Prepend(slot);
        var chosen = typeof(void);
        foreach (var candidate in candidates)
        {
            if (!IsScalarRecord(candidate, wire))
                continue;
            if (chosen != typeof(void))
                throw Error(slot, "more than one record uses the same scalar token here; keep a tag on one of them");
            chosen = candidate;
        }
        return chosen;
    }

    private bool IsScalarRecord(Type type, Type wire) => type.IsDefined(typeof(DefinitionScalarAttribute), false)
        && IsRecord(type) && Get(type).Scalar?.Type == wire;

    internal Type Resolve(Type slot, ref Utf8JsonReader token) => TryReadTag(slot, ref token)
        ?? (_types is null ? Shared : this).Resolve(slot, token.GetString()!);

    internal Type? TryReadTag(Type slot, ref Utf8JsonReader token)
    {
        if (_types is not null)
            return null;
        if (!token.ValueIsEscaped)
            return ReadTagBytes(slot, token.ValueSpan, ref token);
        Span<byte> unescaped = token.ValueSpan.Length <= 256 ? stackalloc byte[256] : new byte[token.ValueSpan.Length];
        return ReadTagBytes(slot, unescaped[..token.CopyString(unescaped)], ref token);
    }

    private Type? ReadTagBytes(Type slot, scoped ReadOnlySpan<byte> bytes, ref Utf8JsonReader token)
    {
        var hash = new HashCode();
        hash.AddBytes(bytes);
        var key = (slot, hash.ToHashCode());
        if (_readTags.TryGetValue(key, out var known) && token.ValueTextEquals(known.Name))
            return known.Type;

        Span<char> chars = bytes.Length <= 256 ? stackalloc char[256] : new char[bytes.Length];
        var tag = chars[..token.CopyString(chars)];
        if (tag.IndexOfAny("+,[]\\*&`\0") >= 0)
            return null;
        tag.Replace('.', '+');
        var type = FindNamedTag(slot, tag);
        if (type is not null)
            _readTags.TryAdd(key, new(bytes.ToArray(), type));
        return type;
    }

    private Type? FindNamedTag(Type slot, ReadOnlySpan<char> tag)
    {
        if (!slot.IsSealed && Find(string.Concat(slot.FullName.AsSpan(), "+", tag)) is { } nested)
            return nested;
        var ns = slot.Namespace;
        if (ns is not null && Find(string.Concat(ns, ".", tag)) is { } local)
            return local;
        if (slot.IsSealed)
            return null;
        if (ns != Home && Find(string.Concat(Home, ".", tag)) is { } definition)
            return definition;
        foreach (var other in Namespaces.Value)
            if (other != ns && other != Home && Find(string.Concat(other, ".", tag)) is { } variant)
                return variant;
        return null;

        Type? Find(string fullName) => EngineAssembly.GetType(fullName) is { } type && type.FullName == fullName
            && slot.IsAssignableFrom(type) && IsRecord(type)
            && (type == slot || slot.IsAbstract || slot.IsInterface || typeof(IDefinitionData).IsAssignableFrom(type)) ? type : null;
    }

    /// <summary>The engine's namespaces from its metadata, which loads no type.</summary>
    private static unsafe string[] ReadNamespaces()
    {
        if (!EngineAssembly.TryGetRawMetadata(out var blob, out var length))
            return []; // The full type list then answers.
        var metadata = new MetadataReader(blob, length);
        var names = new HashSet<StringHandle>();
        foreach (var type in metadata.TypeDefinitions)
            if (metadata.GetTypeDefinition(type).Namespace is { IsNil: false } name)
                names.Add(name);
        return [.. names.Select(metadata.GetString)];
    }

    internal Type Resolve(Type slot, string tag)
    {
        if (!Types.Contains(slot))
            throw Error(slot, "this slot is outside the definition type set");
        var tags = Tags(slot);
        if (tags.TryGetValue(tag, out var type))
            return type;
        var elsewhere = Types.Where(t => IsRecord(t) && (t.Name == tag || Tag(t) == tag)).Select(Tag).Order(StringComparer.Ordinal).ToArray();
        throw Error(slot, $"no definition type has the tag '{tag}' in this slot"
            + (elsewhere.Length > 0 ? $" ('{tag}' is {string.Join(" or ", elsewhere)})" : DidYouMean(tag, tags.Keys))
            + "; regenerate the card definitions if a record was renamed");
    }

    internal FrozenDictionary<string, Type> Tags(Type slot) =>
        _tags.GetOrAdd(slot, static (t, schema) => new(() => schema.FindTags(t)), this).Value;

    /// <summary>The known name closest to a mistyped one, as the end of a message, or nothing when none is close.</summary>
    internal static string DidYouMean(string given, IEnumerable<string> names)
    {
        var (name, distance) = names.Order(StringComparer.Ordinal).Select(known => (known, Distance(given, known)))
            .DefaultIfEmpty((given, int.MaxValue)).MinBy(pair => pair.Item2);
        return distance <= Math.Max(1, given.Length / 3) ? $" (did you mean '{name}'?)" : "";

        // Letters to insert, delete or replace, without regard to case.
        static int Distance(string a, string b)
        {
            var row = Enumerable.Range(0, b.Length + 1).ToArray();
            for (var i = 1; i <= a.Length; i++)
            {
                var diagonal = row[0];
                row[0] = i;
                for (var j = 1; j <= b.Length; j++)
                {
                    var replace = diagonal + (char.ToUpperInvariant(a[i - 1]) == char.ToUpperInvariant(b[j - 1]) ? 0 : 1);
                    diagonal = row[j];
                    row[j] = Math.Min(replace, Math.Min(row[j], row[j - 1]) + 1);
                }
            }
            return row[^1];
        }
    }

    private FrozenDictionary<string, Type> FindTags(Type slot)
    {
        var tags = new Dictionary<string, Type>(StringComparer.Ordinal);
        var spelling = new Dictionary<string, Type>(StringComparer.OrdinalIgnoreCase);
        foreach (var type in Types.Where(t => IsRecord(t) && slot.IsAssignableFrom(t)).OrderBy(t => t.FullName, StringComparer.Ordinal))
        {
            Add(Tag(type), type);
            Add(Tag(slot, type), type);
        }
        return tags.ToFrozenDictionary(StringComparer.Ordinal);

        void Add(string tag, Type type)
        {
            if (spelling.TryGetValue(tag, out var other) && other != type)
                throw Error(slot, $"tag '{tag}' names both {other.FullName} and {type.FullName}; give the records distinct names");
            spelling[tag] = type;
            tags[tag] = type;
        }
    }

    internal void CheckValue(Type slot, object? value)
    {
        if (value is null)
        {
            if (slot.IsValueType && Nullable.GetUnderlyingType(slot) is null)
                throw Error(slot, "a value is required");
            return;
        }
        var actual = value.GetType();
        if (!(_types ?? Shared.Types).Contains(actual) || !(Nullable.GetUnderlyingType(slot) ?? slot).IsAssignableFrom(actual))
            throw Error(slot, $"{actual.FullName} is outside the type set for this slot");
        if (value is Guid id && id != Guid.Empty)
            throw Error(slot, "only the symbolic defending player is allowed in a definition");
    }

    internal static InvalidOperationException Error(Type type, string message) => new($"{type.FullName}: {message}.");
}
