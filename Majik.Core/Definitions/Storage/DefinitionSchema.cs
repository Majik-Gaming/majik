using System.Collections.Concurrent;
using System.Collections.Frozen;
using System.Reflection;
using Majik.Core.ValueObjects;
using Majik.Core.Definitions.Metadata;

namespace Majik.Core.Definitions.Storage;

/// <summary>The closed universe of definition values. Plans and slot tag maps bind on first use.</summary>
internal sealed class DefinitionSchema
{
    private static readonly Lazy<DefinitionSchema> Engine = new(() => new(typeof(CardDefinition).Assembly.GetTypes()));
    private readonly ConcurrentDictionary<Type, Lazy<DefinitionShape>> _shapes = new();
    private readonly ConcurrentDictionary<Type, Lazy<FrozenDictionary<string, Type>>> _tags = new();
    private readonly ConcurrentDictionary<(Type Slot, Type Wire), Type> _scalarTypes = new();

    internal static DefinitionSchema Shared => Engine.Value;
    internal FrozenSet<Type> Types { get; }

    internal DefinitionSchema(IEnumerable<Type> source)
    {
        var candidates = source.Where(t => !t.ContainsGenericParameters).ToHashSet();
        var types = new HashSet<Type>();
        Visit(typeof(IDefinitionData));
        Types = types.ToFrozenSet();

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
        if (!IsRecord(type))
            throw Error(type, "this type is outside the definition record set");
        return _shapes.GetOrAdd(type, t => new(() => DefinitionShape.Bind(this, t))).Value;
    }

    internal bool IsRecord(Type type) => Types.Contains(type) && !type.IsAbstract && !type.IsInterface
        && !DefinitionValues.IsScalar(type) && DefinitionValues.Components(type) is null;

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
        if (wire == typeof(string))
            return IsRecord(slot) && Get(slot).Scalar?.Type == wire ? slot : null;
        var type = _scalarTypes.GetOrAdd((slot, wire), key =>
        {
            var candidates = Types.Where(candidate => (candidate == key.Slot || candidate.DeclaringType == key.Slot)
                && IsRecord(candidate) && candidate.IsDefined(typeof(DefinitionScalarAttribute), false)
                && Get(candidate).Scalar?.Type == key.Wire).ToArray();
            return candidates.Length switch
            {
                0 => typeof(void),
                1 => candidates[0],
                _ => throw Error(key.Slot, "more than one record uses the same scalar token here; keep a tag on one of them"),
            };
        });
        return type == typeof(void) ? null : type;
    }

    internal Type Resolve(Type slot, string tag)
    {
        if (!Types.Contains(slot))
            throw Error(slot, "this slot is outside the definition type set");
        var tags = _tags.GetOrAdd(slot, t => new(() => FindTags(t))).Value;
        if (tags.TryGetValue(tag, out var type))
            return type;
        var elsewhere = Types.Where(t => IsRecord(t) && (t.Name == tag || Tag(t) == tag)).Select(Tag).Order(StringComparer.Ordinal).ToArray();
        throw Error(slot, $"no definition type has the tag '{tag}' in this slot"
            + (elsewhere.Length > 0 ? $" ('{tag}' is {string.Join(" or ", elsewhere)})" : DidYouMean(tag, tags.Keys))
            + "; regenerate the card definitions if a record was renamed");
    }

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
        if (!Types.Contains(actual) || !(Nullable.GetUnderlyingType(slot) ?? slot).IsAssignableFrom(actual))
            throw Error(slot, $"{actual.FullName} is outside the type set for this slot");
        if (value is Guid id && id != Guid.Empty)
            throw Error(slot, "only the symbolic defending player is allowed in a definition");
    }

    internal static InvalidOperationException Error(Type type, string message) => new($"{type.FullName}: {message}.");
}
