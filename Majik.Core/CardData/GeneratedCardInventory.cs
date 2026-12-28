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

    internal static IEnumerable<string> RegisteredNames() =>
        Compiled.Value.Registrations.Where(registration => !IsGenerated(registration.Type)).Select(registration => registration.Name)
            .Concat(Source().Select(card => card.Name));

    private static IEnumerable<(string Name, string ClassKey)> Source()
    {
        var packed = NamedCardFactory.PackedNames;
        return packed.Length == 0 ? CompiledGenerated()
            : CompiledGenerated().ExceptBy(packed.Select(card => card.Name), card => card.Name, StringComparer.Ordinal)
                .Concat(packed);
    }

    internal static IEnumerable<(string Name, string ClassKey)> CompiledGenerated() =>
        Compiled.Value.Registrations.Where(registration => IsGenerated(registration.Type))
            .Select(registration => (registration.Name, registration.Type.Name));

    // Catalog validation uses only registrations, so it can run before the seed or any declaration is read.
    internal static IEnumerable<(string Name, string Key, string Origin)> CompiledRegistrations(IReadOnlySet<string>? moved)
    {
        foreach (var name in CardNameAliases.Names)
            yield return (name, "", $"alias for '{CardNameAliases.Resolve(name)}'");
        foreach (var (type, name) in Compiled.Value.Registrations)
            if (moved?.Contains(name) != true || !IsGenerated(type))
                yield return (name, type.Name, $"compiled class {type.FullName}");
        foreach (var name in ImplementedCardNames.InlineFallbackNames)
            yield return (name, "", $"inline fallback for '{name}'");
        foreach (var name in NamedCardFactory.GeneratedJsonCardNames)
            yield return (name, "", $"legacy JSON registration for '{name}'");
    }

    /// <summary>The index over a list of generated cards. A name listed twice is an error.</summary>
    internal static FrozenDictionary<string, Entry> Index(IEnumerable<(string Name, string ClassKey)> source) =>
        // The generated dispatch routes declarations through DefinitionBuild with the game's context.
        source.ToDictionary(card => card.Name, card => new Entry(card.Name, card.ClassKey, UsesContext: true), StringComparer.Ordinal)
            .ToFrozenDictionary(StringComparer.Ordinal);

    private static bool IsGenerated(Type type) => type.Namespace == DefinitionGenerator.GeneratedNamespace;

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
