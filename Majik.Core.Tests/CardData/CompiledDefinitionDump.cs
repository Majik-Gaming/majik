using Majik.Core.CardData;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.CardData;

/// <summary>The compiled-side witness for comparing later representations of the same source tree.</summary>
internal static class CompiledDefinitionDump
{
    internal const string Namespace = "Majik.Core.CardData.Defined.Generated";

    internal sealed record Row(string Name, string ClassKey, CardDefinition Declaration, CardDefinition Print);

    private static IEnumerable<Type> Classes() =>
        typeof(CardDefinition).Assembly.GetTypes().Where(type => !type.IsNested && type.Namespace == Namespace);

    internal static IEnumerable<string> CompiledNames() =>
        Classes().Select(type => (string)type.GetField("CardName")!.GetRawConstantValue()!);

    /// <summary>All authored declarations, independently reading the generated classes and the handwritten registrations.</summary>
    internal static IEnumerable<(string Name, CardDefinition Definition)> Declarations() =>
        CompiledDeclarations().Select(row => (row.Name, row.Declaration))
            .Concat(GeneratedCardInventory.RegisteredNames().Distinct(StringComparer.Ordinal)
                .Where(name => !GeneratedCardInventory.Contains(name))
                .Select(name => (Name: name, Definition: NamedCardFactory.DeclaredDefinitionOf(name)))
                .Where(row => row.Definition is not null)
                .Select(row => (row.Name, row.Definition!)));

    private static IEnumerable<(string Name, string ClassKey, CardDefinition Declaration)> CompiledDeclarations() =>
        Classes().Select(type => ((string)type.GetField("CardName")!.GetRawConstantValue()!, type.Name,
            (CardDefinition)type.GetProperty("Definition")!.GetValue(null)!));

    internal static Row[] Capture()
    {
        // The seed supplies only printed facts. Admission would consult the inventory under test.
        var repository = new EmbeddedCardRepository(() =>
        {
            using var seed = typeof(CardDefinition).Assembly.GetManifestResourceStream(EmbeddedCardRepository.DefaultResourceName)!;
            return CardSeed.ToEntities(CardSeed.Read(seed), deriveImplemented: false);
        });
        return [.. CompiledDeclarations()
            .Select(row =>
            {
                var seed = repository.GetByName(row.Name);
                var printed = seed is null ? row.Declaration : SeedFaces.Read(seed.CanonicalRow ?? seed, row.Declaration);
                return new Row(row.Name, row.ClassKey, row.Declaration, printed);
            })
            .OrderBy(row => row.Name, StringComparer.Ordinal)];
    }

    internal static string[] Differences(IEnumerable<Row> expected, IEnumerable<Row> actual)
    {
        var before = expected.ToDictionary(row => row.Name, StringComparer.Ordinal);
        var after = actual.ToDictionary(row => row.Name, StringComparer.Ordinal);
        return [.. before.Keys.Union(after.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal)
            .Select(name => !before.TryGetValue(name, out var old) ? $"extra: {name}"
                : !after.TryGetValue(name, out var current) ? $"missing: {name}"
                : current != old ? $"changed: {name}" : null)
            .OfType<string>()];
    }
}
