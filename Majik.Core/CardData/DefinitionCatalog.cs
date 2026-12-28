using System.Collections.Frozen;
using System.Collections.Immutable;
using Majik.Core.Definitions;
using Majik.Core.Definitions.Storage;

namespace Majik.Core.CardData;

/// <summary>Disjoint compiled and packed declarations for one build.</summary>
internal sealed class DefinitionCatalog
{
    private readonly DefinitionPack _pack;
    private readonly Func<string, CardDefinition?> _compiled;
    private readonly FrozenDictionary<string, int>? _packedSlots;

    internal DefinitionCatalog(DefinitionPack pack, Func<string, CardDefinition?> compiled,
        IEnumerable<(string Name, string Key, string Kind, string Origin)> registrations,
        string[] definitions, string[] context, IReadOnlySet<string>? moved = null)
    {
        _pack = pack;
        _compiled = compiled;

        if (pack.Count == 0 && (moved is null || moved.Count == 0))
        {
            DefinitionNames = definitions;
            ContextNames = context;
            return;
        }

        var entries = pack.Entries().ToArray();
        var packedNames = new Dictionary<string, int>(pack.Count, StringComparer.Ordinal);
        var packedKeys = new Dictionary<string, string>(pack.Count, StringComparer.OrdinalIgnoreCase);
        for (var slot = 0; slot < entries.Length; slot++)
        {
            var (name, key) = entries[slot];
            packedNames.Add(name, slot);
            if (!packedKeys.TryAdd(key, name))
                throw new InvalidOperationException(
                    $"Class key '{key}' is registered for '{packedKeys[key]}' and '{name}' in {pack.Origin}.");
        }

        if (moved is not null)
            foreach (var name in moved)
                if (!packedNames.ContainsKey(name))
                    throw new InvalidOperationException($"Expected '{name}' in {pack.Origin}.");

        foreach (var (name, key, kind, origin) in registrations)
        {
            if (packedNames.TryGetValue(name, out var slot))
                throw Overlap($"Card '{name}'", kind, origin, name, entries[slot].ClassKey);
            if (packedKeys.TryGetValue(key, out var otherName))
                throw Overlap($"Class key '{key}' for '{name}'", kind, origin, otherName, entries[packedNames[otherName]].ClassKey);
        }

        _packedSlots = packedNames.ToFrozenDictionary(StringComparer.Ordinal);
        var sortedNames = packedNames.Keys.ToArray();
        Array.Sort(sortedNames, StringComparer.Ordinal);
        DefinitionNames = WithPackedNames(definitions);
        ContextNames = WithPackedNames(context);

        string[] WithPackedNames(string[] names) => names.Length == 0 ? sortedNames
            : names.Union(sortedNames, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();

        InvalidOperationException Overlap(string identity, string kind, string origin, string name, string key) =>
            new($"{identity} is registered as {kind} '{origin}' and in {pack.Origin} as '{name}' ({key}).");
    }

    internal ImmutableArray<string> PackedNames => _packedSlots?.Keys ?? [];
    internal IEnumerable<(string Name, string ClassKey)> PackedEntries => _pack.Entries();
    internal string[] DefinitionNames { get; }
    internal string[] ContextNames { get; }

    /// <summary>Whether this is the registered instance itself, answered without reading a packed text.</summary>
    internal bool IsRegistered(CardDefinition definition) =>
        _packedSlots?.TryGetValue(definition.Name, out var slot) == true
            ? _pack.HasPublished(slot, definition)
            : ReferenceEquals(_compiled(definition.Name), definition);

    internal CardDefinition? Find(string name) =>
        name is not null && _packedSlots?.TryGetValue(name, out var slot) == true
            ? _pack.DefinitionAt(slot, name)
            : _compiled(name!);
}
