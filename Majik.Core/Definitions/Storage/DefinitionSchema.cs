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

    internal Type Resolve(Type slot, string tag)
    {
        if (!Types.Contains(slot))
            throw Error(slot, "this slot is outside the definition type set");
        if (!_tags.GetOrAdd(slot, t => new(() => FindTags(t))).Value.TryGetValue(tag, out var type))
            throw Error(slot, $"no definition type has the tag '{tag}' in this slot");
        return type;
    }

    private FrozenDictionary<string, Type> FindTags(Type slot)
    {
        var tags = new Dictionary<string, Type>(StringComparer.Ordinal);
        foreach (var type in Types.Where(t => IsRecord(t) && slot.IsAssignableFrom(t)).OrderBy(t => t.FullName, StringComparer.Ordinal))
        {
            var tag = Tag(type);
            if (!tags.TryAdd(tag, type))
                throw Error(slot, $"tag '{tag}' names both {tags[tag].FullName} and {type.FullName}; give the records distinct names");
        }
        return tags.ToFrozenDictionary(StringComparer.Ordinal);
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
