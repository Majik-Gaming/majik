using System.Collections.Frozen;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Definitions.Storage;

namespace Majik.TestSupport;

/// <summary>Installs the alternate source for an isolated test process before any game is built.</summary>
public static class PackedDefinitionTestSetup
{
    public static void Install()
    {
        var cards = GeneratedCardInventory.CompiledGenerated().ToArray();
        if (cards.Length == 0)
            throw new InvalidOperationException("The packed suite needs a nonempty generated cohort.");
        var bytes = DefinitionPackWriter.Write(cards.Select(card => new DefinitionPackWriter.Input(
            card.ClassKey, card.Name, Text(card.ClassKey, card.Name))));
        NamedCardFactory.UseTestCatalog(NamedCardFactory.WithPack(
            DefinitionPack.Open(bytes, "test definitions.pack"),
            cards.Select(card => card.Name).ToFrozenSet(StringComparer.Ordinal)));

        static byte[] Text(string key, string name) => GeneratedDefinitionTestFiles.Exported is { } folder
            ? File.ReadAllBytes(Path.Combine(folder, key + DefinitionOutput.DataSuffix))
            : DefinitionText.Write(key, NamedCardFactory.CompiledDeclaration(name)!);
    }
}
