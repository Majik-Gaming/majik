using System.Collections.Frozen;
using Majik.Core.CardData;
using Majik.Core.Definitions.Storage;

namespace Majik.TestSupport;

/// <summary>Installs the alternate source for an isolated test process before any game is built.</summary>
public static class PackedDefinitionTestSetup
{
    public static void Install()
    {
        var cards = GeneratedCardInventory.CompiledGenerated().ToArray();
        var bytes = DefinitionPackWriter.Write(cards.Select(card => new DefinitionPackWriter.Input(
            card.ClassKey, card.Name, DefinitionText.Write(card.ClassKey, NamedCardFactory.CompiledDeclaration(card.Name)!))));
        NamedCardFactory.UseTestCatalog(NamedCardFactory.WithPack(
            DefinitionPack.Open(bytes, "test definitions.pack"),
            cards.Select(card => card.Name).ToFrozenSet(StringComparer.Ordinal)));
    }
}
