using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Reflection;
using Majik.Core.Definitions;

namespace Majik.Core.CardData;

/// <summary>The generated definitions installed in this build. The index never evaluates a declaration.</summary>
internal static class GeneratedCardInventory
{
    internal readonly record struct Entry(string Name, string ClassKey, bool UsesContext)
    {
        internal CardDefinition Declaration => NamedCardFactory.RequireDefinition(Name);
    }

    private sealed record CompiledCards(ImmutableArray<Type> Types, ImmutableArray<(Type Type, string Name)> Registrations);

    private static readonly Lazy<CompiledCards> Compiled = new(DiscoverCompiled);
    private static readonly Lazy<FrozenDictionary<string, Entry>> Generated = new(() => Index(NamedCardFactory.PackedEntries));

    internal static ImmutableArray<Entry> Entries => Generated.Value.Values;
    internal static ImmutableArray<string> Names => Generated.Value.Keys;
    internal static bool Contains(string name) => Generated.Value.ContainsKey(name);

    /// <summary>The engine's types. No generated definition is among them, so each <c>[CardName]</c> is written by hand.</summary>
    internal static ImmutableArray<Type> HandWrittenTypes => Compiled.Value.Types;

    internal static Type? HandWrittenTypeFor(string name) =>
        Compiled.Value.Registrations.FirstOrDefault(registration => registration.Name == name).Type;

    internal static IEnumerable<string> RegisteredNames()
    {
        var packed = NamedCardFactory.PackedNames;
        var compiled = Compiled.Value.Registrations.Select(registration => registration.Name);
        return compiled.Concat(packed);
    }

    /// <summary>The index over a list of generated cards. A name listed twice is an error.</summary>
    internal static FrozenDictionary<string, Entry> Index(IEnumerable<(string Name, string ClassKey)> source) =>
        // The generated dispatch routes declarations through DefinitionBuild with the game's context.
        source.ToDictionary(card => card.Name, card => new Entry(card.Name, card.ClassKey, UsesContext: true), StringComparer.Ordinal)
            .ToFrozenDictionary(StringComparer.Ordinal);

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
        return new([.. types], registrations.ToImmutable());
    }

    private static Type[] LoadableTypes()
    {
        try { return typeof(CardNameAttribute).Assembly.GetTypes(); }
        catch (ReflectionTypeLoadException e) { return [.. e.Types.OfType<Type>()]; }
    }
}
