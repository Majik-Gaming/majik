using Majik.Core.CardData;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Tests.CardData;

[Trait("Category", "Guard")]
public sealed class GeneratedCardInventoryTests
{
    [Fact]
    public void EveryCompiledDefinitionHasTheSameInventoryEntry()
    {
        var expected = CompiledDefinitionDump.Capture();
        Assert.NotEmpty(expected);
        var context = NamedCardFactory.ContextEntryPointNames.ToHashSet(StringComparer.Ordinal);
        var actual = GeneratedCardInventory.Entries.Select(entry =>
        {
            Assert.Equal(context.Contains(entry.Name), entry.UsesContext);
            return new CompiledDefinitionDump.Row(entry.Name, entry.ClassKey, entry.Declaration,
                NamedCardFactory.DefinitionOf(entry.Name)!);
        });
        Assert.Empty(CompiledDefinitionDump.Differences(expected, actual));
    }

    [Fact]
    public void TheDumpReportsMissingExtraAndChangedRows()
    {
        static CompiledDefinitionDump.Row Row(string name)
        {
            var definition = CardDefinition.Land(name).Build();
            return new(name, name, definition, definition);
        }

        var before = Row("Changed");
        var changed = before with { ClassKey = "ChangedKey" };
        Assert.Equal(["changed: Changed", "extra: Extra", "missing: Missing"],
            CompiledDefinitionDump.Differences([Row("Missing"), before], [changed, Row("Extra")]));
        var different = Row("Different").Declaration;
        Assert.Equal(["changed: Changed"],
            CompiledDefinitionDump.Differences([before], [before with { Declaration = different }]));
        Assert.Equal(["changed: Changed"],
            CompiledDefinitionDump.Differences([before], [before with { Print = different }]));
    }
}
