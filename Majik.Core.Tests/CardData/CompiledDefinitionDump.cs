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

    internal static Row[] Capture()
    {
        // The seed supplies only printed facts. Admission would consult the inventory under test.
        var repository = new EmbeddedCardRepository(() =>
        {
            using var seed = typeof(CardDefinition).Assembly.GetManifestResourceStream(EmbeddedCardRepository.DefaultResourceName)!;
            return CardSeed.ToEntities(CardSeed.Read(seed), deriveImplemented: false);
        });
        return [.. Classes()
            .Select(type =>
            {
                var name = (string)type.GetField("CardName")!.GetRawConstantValue()!;
                var declaration = (CardDefinition)type.GetProperty("Definition")!.GetValue(null)!;
                var seed = repository.GetByName(name);
                var printed = seed is null ? declaration : SeedFaces.Read(seed.CanonicalRow ?? seed, declaration);
                return new Row(name, type.Name, declaration, printed);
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
