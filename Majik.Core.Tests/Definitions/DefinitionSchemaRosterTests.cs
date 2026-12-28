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
        foreach (var type in schema.Types.OrderBy(t => t.FullName, StringComparer.Ordinal).Where(schema.IsRecord))
        {
            try { schema.Get(type); }
            catch (InvalidOperationException error) { failures.Add(error.Message); }
        }
        var records = schema.Types.Where(schema.IsRecord).ToArray();
        var irregular = records.Where(type => type.GetMembers(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic
                | System.Reflection.BindingFlags.DeclaredOnly | System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Instance)
            .Any(member => member.IsDefined(typeof(DefinitionConstructorAttribute), false))).OrderBy(type => type.FullName, StringComparer.Ordinal).ToArray();
        output.WriteLine($"Schema: {schema.Types.Count} types, {records.Length} record shapes, {irregular.Length} explicit construction paths.");
        foreach (var type in irregular)
            output.WriteLine(type.FullName);
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }
}
