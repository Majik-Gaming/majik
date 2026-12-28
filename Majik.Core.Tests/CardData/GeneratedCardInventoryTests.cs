using Majik.Core.CardData;
using Xunit;

namespace Majik.Core.Tests.CardData;

[Trait("Category", "Guard")]
public sealed class GeneratedCardInventoryTests
{
    [Fact]
    public void EveryPackedDefinitionHasAnInventoryEntry()
    {
        var expected = NamedCardFactory.PackedEntries.ToDictionary(row => row.Name, row => row.ClassKey, StringComparer.Ordinal);
        Assert.NotEmpty(expected);
        var context = NamedCardFactory.ContextEntryPointNames.ToHashSet(StringComparer.Ordinal);
        Assert.Equal(expected.Count, GeneratedCardInventory.Entries.Length);
        foreach (var entry in GeneratedCardInventory.Entries)
        {
            Assert.Equal(expected[entry.Name], entry.ClassKey);
            Assert.True(entry.UsesContext && context.Contains(entry.Name));
        }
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
