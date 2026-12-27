using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Reflection;
using Majik.Core.CardText;
using Majik.Core.Definitions;

namespace Majik.Core.CardData;

/// <summary>The generated definitions installed in this build. The index never evaluates a declaration.</summary>
internal static class GeneratedCardInventory
{
    internal readonly record struct Entry(string Name, string ClassKey, bool UsesContext)
    {
        internal CardDefinition Declaration => NamedCardFactory.RequireDefinition(Name);
    }

    private sealed record Index(FrozenDictionary<string, Entry> Generated, ImmutableArray<Type> HandWrittenTypes);

    private static readonly Lazy<Index> Compiled = new(Discover);

    internal static ImmutableArray<Entry> Entries => Compiled.Value.Generated.Values;
    internal static ImmutableArray<string> Names => Compiled.Value.Generated.Keys;
    internal static bool Contains(string name) => Compiled.Value.Generated.ContainsKey(name);

    // Consumers that examine a factory's methods or attributes only need the compiled types
    // left after removing the generated definitions.
    internal static ImmutableArray<Type> HandWrittenTypes => Compiled.Value.HandWrittenTypes;

    internal static IEnumerable<string> RegisteredNames() =>
        Names.Concat(HandWrittenTypes.SelectMany(type => type.GetCustomAttributes<CardNameAttribute>(inherit: false)
            .Select(attribute => attribute.Name).Where(name => !string.IsNullOrWhiteSpace(name))));

    private static Index Discover()
    {
        var generated = new Dictionary<string, Entry>(StringComparer.Ordinal);
        var handWritten = ImmutableArray.CreateBuilder<Type>();
        foreach (var type in LoadableTypes())
        {
            if (type.Namespace != DefinitionGenerator.GeneratedNamespace)
            {
                handWritten.Add(type);
                continue;
            }

            // Closures emitted inside a declaration have the same namespace as their host.
            if (type.IsNested) continue;
            var name = type.GetCustomAttribute<CardNameAttribute>(inherit: false)?.Name;
            if (string.IsNullOrWhiteSpace(name))
                throw new InvalidOperationException($"Generated definition '{type.Name}' has no registered name.");
            // The generated dispatch routes declarations through DefinitionBuild with the game's context.
            generated.Add(name, new(name, type.Name, UsesContext: true));
        }

        return new(generated.ToFrozenDictionary(StringComparer.Ordinal), handWritten.ToImmutable());
    }

    private static IEnumerable<Type> LoadableTypes()
    {
        try { return typeof(CardNameAttribute).Assembly.GetTypes(); }
        catch (ReflectionTypeLoadException e) { return e.Types.OfType<Type>(); }
    }
}
