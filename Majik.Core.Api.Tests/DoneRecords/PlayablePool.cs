using Majik.Core.CardData;

namespace Majik.Core.Api.Tests.DoneRecords;

/// <summary>
/// The playable cards by how they are built, counted from what ships and not from a search of the pool: the done records
/// and the list of names with a definition. A guard over the cards built another way compares its own list with this one.
/// So a broken search is seen, and the list may become empty: every card built from its text gets a definition in time.
/// </summary>
internal static class PlayablePool
{
    /// <summary>The cards whose record proves every line.</summary>
    internal static IReadOnlySet<string> Proved { get; } = CardRecords.All.Values
        .Where(record => record.Lines.Count > 0 && record.Lines.All(line => line.IsProved))
        .Select(record => record.Card).ToHashSet(StringComparer.Ordinal);

    /// <summary>The proved cards of one face that no definition builds: from their text, or by a factory.</summary>
    internal static IReadOnlySet<string> OfOneFaceWithoutADefinition { get; } = Proved
        .Except(NamedCardFactory.GeneratedDefinitionNames)
        .Where(name => EmbeddedCardRepository.Shared.GetByName(name) is { CanonicalRow: null, Faces.Count: 0 })
        .ToHashSet(StringComparer.Ordinal);

    /// <summary>What one list has and the other lacks; empty when they are the same.</summary>
    internal static IEnumerable<string> Difference(IEnumerable<string> listed, IReadOnlySet<string> shipped)
    {
        var names = listed.ToHashSet(StringComparer.Ordinal);
        return names.Except(shipped).Select(name => $"{name}: listed, and not in what ships")
            .Concat(shipped.Except(names).Select(name => $"{name}: ships, and is not listed")).Order(StringComparer.Ordinal);
    }
}
