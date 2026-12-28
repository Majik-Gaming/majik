using System.Text.Json;
using Majik.Core.CardData;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

[Trait("Category", "Guard")]
public sealed class GeneratedCardInventoryTests
{
    /// <summary>The files say what is expected. The inventory reads the pack, which the build makes of them.</summary>
    [Fact]
    public void EveryDefinitionFileHasItsInventoryEntry()
    {
        var expected = Directory.EnumerateFiles(GeneratedDefinitionTestFiles.Folder).Select(path =>
        {
            using var file = JsonDocument.Parse(File.ReadAllBytes(path));
            return (Name: file.RootElement.GetProperty("name").GetString()!,
                ClassKey: file.RootElement.GetProperty("classKey").GetString()!);
        }).ToDictionary(row => row.Name, row => row.ClassKey, StringComparer.Ordinal);
        Assert.NotEmpty(expected);
        var context = NamedCardFactory.ContextEntryPointNames.ToHashSet(StringComparer.Ordinal);
        Assert.Equal(expected.Count, GeneratedCardInventory.Entries.Length);
        foreach (var entry in GeneratedCardInventory.Entries)
        {
            Assert.Equal(expected[entry.Name], entry.ClassKey);
            Assert.True(entry.UsesContext && context.Contains(entry.Name));
        }
        Assert.True(expected.Keys.ToHashSet(StringComparer.Ordinal).IsSubsetOf(ImplementedCardNames.All));
    }

    // The source may become a list that names no compiled class.
    [Fact]
    public void TheIndexTakesAnyListOfCards_AndRefusesANameListedTwice()
    {
        var index = GeneratedCardInventory.Index([("Tarmogoyf", "Tarmogoyf"), ("No Class Has This Name", "NoClassHasThisName")]);
        Assert.Equal(["No Class Has This Name", "Tarmogoyf"], index.Keys.Order(StringComparer.Ordinal));
        Assert.Equal("NoClassHasThisName", index["No Class Has This Name"].ClassKey);
        Assert.Same(NamedCardFactory.RequireDefinition("Tarmogoyf"), index["Tarmogoyf"].Declaration);
        Assert.Throws<InvalidOperationException>(() => index["No Class Has This Name"].Declaration);
        Assert.Throws<ArgumentException>(() => GeneratedCardInventory.Index([("Tarmogoyf", "One"), ("Tarmogoyf", "Two")]));
    }
}
