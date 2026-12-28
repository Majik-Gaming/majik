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

    private sealed record CompiledCards(Type[] Types, ImmutableArray<(Type Type, string Name)> Registrations);

    private static readonly Lazy<CompiledCards> Compiled = new(DiscoverCompiled);
    private static readonly Lazy<FrozenDictionary<string, Entry>> Generated = new(() => Index(Source()));
    private static readonly Lazy<ImmutableArray<Type>> OtherTypes = new(() =>
        [.. Compiled.Value.Types.Where(type => !IsGenerated(type))]);

    internal static ImmutableArray<Entry> Entries => Generated.Value.Values;
    internal static ImmutableArray<string> Names => Generated.Value.Keys;
    internal static bool Contains(string name) => Generated.Value.ContainsKey(name);

    // Consumers that examine a factory's methods or attributes only need the compiled types
    // left after removing the generated definitions.
    internal static ImmutableArray<Type> HandWrittenTypes => OtherTypes.Value;

    internal static IEnumerable<string> RegisteredNames()
    {
        var packed = NamedCardFactory.PackedNames;
        var compiled = Compiled.Value.Registrations.Select(registration => registration.Name);
        return packed.IsEmpty ? compiled : compiled.Except(packed, StringComparer.Ordinal).Concat(packed);
    }

    private static IEnumerable<(string Name, string ClassKey)> Source()
    {
        var packed = NamedCardFactory.PackedNames;
        return packed.IsEmpty ? CompiledGenerated()
            : CompiledGenerated().ExceptBy(packed, card => card.Name, StringComparer.Ordinal)
                .Concat(NamedCardFactory.PackedEntries);
    }

    internal static IEnumerable<(string Name, string ClassKey)> CompiledGenerated() =>
        Compiled.Value.Registrations.Where(registration => IsGenerated(registration.Type))
            .Select(registration => (registration.Name, registration.Type.Name));

    /// <summary>The index over a list of generated cards. A name listed twice is an error.</summary>
    internal static FrozenDictionary<string, Entry> Index(IEnumerable<(string Name, string ClassKey)> source) =>
        // The generated dispatch routes declarations through DefinitionBuild with the game's context.
        source.ToDictionary(card => card.Name, card => new Entry(card.Name, card.ClassKey, UsesContext: true), StringComparer.Ordinal)
            .ToFrozenDictionary(StringComparer.Ordinal);

    internal static bool IsGeneratedNamespace(ReadOnlySpan<char> ns) =>
        ns.SequenceEqual(DefinitionGenerator.GeneratedNamespace);

    private static bool IsGenerated(Type type) => IsGeneratedNamespace(type.Namespace);

    private static CompiledCards DiscoverCompiled()
    {
        var types = LoadableTypes();
        var registrations = ImmutableArray.CreateBuilder<(Type Type, string Name)>();
        foreach (var type in types)
        {
            foreach (var attribute in type.GetCustomAttributes<CardNameAttribute>(inherit: false))
            {
                if (!string.IsNullOrWhiteSpace(attribute.Name))
                    registrations.Add((type, attribute.Name));
            }
        }
        return new(types, registrations.ToImmutable());
    }

    private static Type[] LoadableTypes()
    {
        try { return typeof(CardNameAttribute).Assembly.GetTypes(); }
        catch (ReflectionTypeLoadException e) { return [.. e.Types.OfType<Type>()]; }
    }
}
