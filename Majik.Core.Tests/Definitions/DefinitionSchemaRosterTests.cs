using System.Reflection;
using Majik.Core.Definitions.Metadata;
using Majik.Core.Definitions.Storage;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Definitions;

[Trait("Category", "Guard")]
public sealed class DefinitionSchemaRosterTests(ITestOutputHelper output)
{
    [Fact]
    public void EveryDefinitionTypeHasOneConstructionPlan()
    {
        var schema = DefinitionSchema.Shared;
        var failures = new List<string>();
        var records = schema.Types.Where(schema.IsRecord).OrderBy(type => type.FullName, StringComparer.Ordinal).ToArray();
        var slots = new HashSet<Type>();
        foreach (var type in records)
        {
            try
            {
                foreach (var member in schema.Get(type).Members)
                    slots.UnionWith(DeclaredSlots(member.Type));
            }
            catch (InvalidOperationException error) { failures.Add(error.Message); }
        }
        foreach (var slot in slots.OrderBy(t => t.FullName, StringComparer.Ordinal))
        {
            if (records.FirstOrDefault(slot.IsAssignableFrom) is not { } candidate)
                continue;
            try { schema.Resolve(slot, DefinitionSchema.Tag(candidate)); }
            catch (InvalidOperationException error) { failures.Add(error.Message); }
        }

        const BindingFlags declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly
            | BindingFlags.Static | BindingFlags.Instance;
        var irregular = records.Where(type => type.GetMembers(declared)
            .Any(member => member.IsDefined(typeof(DefinitionConstructorAttribute), false))).ToArray();
        output.WriteLine($"Schema: {schema.Types.Count} types, {records.Length} record shapes, {irregular.Length} explicit construction paths.");
        foreach (var type in irregular)
            output.WriteLine(type.FullName);
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    private static IEnumerable<Type> DeclaredSlots(Type type) =>
        DefinitionValues.Components(type) is { } components ? components.SelectMany(DeclaredSlots) : [type];
}
