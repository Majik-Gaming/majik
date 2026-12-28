using System.Diagnostics;
using Majik.Core.Definitions;
using Majik.Core.Definitions.Storage;
using Majik.Core.Tests.CardData;
using Majik.Core.Tests.Definitions.Cases;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Definitions;

/// <summary>Rebuilds the record cases and compiled declarations through the schema, entirely in memory.</summary>
[Trait("Category", "Guard")]
public sealed class DefinitionSchemaRoundTripTests(ITestOutputHelper output)
{
    private static DefinitionSchema Schema => DefinitionSchema.Shared;

    [Fact]
    public void EachRecordCaseRoundTrips()
    {
        var count = 0;
        var errors = new List<string>();
        foreach (var (type, example) in DefinitionCases.All)
        {
            try
            {
                var original = example.Example();
                var copy = Check(type, original);
                if (example.OneInstance)
                    Assert.Same(original, copy);

                foreach (var different in example.Different())
                    Assert.NotEqual(copy, Check(type, different));
                count++;
            }
            catch (Exception error)
            {
                errors.Add($"{type.FullName}: {error.Message}");
            }
        }
        output.WriteLine($"Round-tripped {count} record cases.");
        Assert.True(errors.Count == 0, string.Join(Environment.NewLine, errors));
    }

    [Fact]
    public void EachRefusedConstructionThrowsThroughTheSchema()
    {
        var errors = new List<string>();
        var count = 0;
        foreach (var (type, example) in DefinitionCases.All)
        {
            foreach (var refusal in example.Refused())
            {
                count++;
                var direct = Record.Exception(() => refusal.Direct());
                var throughSchema = Record.Exception(() => refusal.ThroughSchema());
                if (direct is not ArgumentException expected || throughSchema is not ArgumentException actual
                    || expected.GetType() != actual.GetType() || expected.ParamName != actual.ParamName)
                    errors.Add($"{type.FullName}: expected {direct?.GetType().Name} ({direct?.Message}), got {throughSchema?.GetType().Name ?? "no exception"} ({throughSchema?.Message}).");
            }
        }
        output.WriteLine($"Checked {count} refused constructions.");
        Assert.True(count > 0 && errors.Count == 0, string.Join(Environment.NewLine, errors));
    }

    [Fact]
    public void EveryCompiledDeclarationRoundTrips()
    {
        var watch = Stopwatch.StartNew();
        var count = 0;
        var failures = new List<string>();
        foreach (var (name, declaration) in CompiledDefinitionDump.Declarations())
        {
            try { Check(typeof(CardDefinition), declaration); }
            catch (Exception error) { failures.Add($"{name}: {error.Message}"); }
            count++;
        }
        output.WriteLine($"Round-tripped {count} compiled declarations in {watch.Elapsed.TotalSeconds:F2} s.");
        Assert.True(count > 0, "The compiled witness must contain declarations.");
        Assert.True(failures.Count == 0, $"{failures.Count} failed.{Environment.NewLine}{string.Join(Environment.NewLine, failures.Take(30))}");
    }

    [Fact]
    public void SupportingValuesPreserveSymbolsAndCollectionState()
    {
        var cost = Majik.Core.ValueObjects.ManaCost.Parse("{X}{2}{C}{W/U}{2/W}{G/W/P}{W}");
        Check(cost.GetType(), cost);
        var defender = Majik.Core.Players.PlayerRef.DefendingPlayer;
        Check(defender.GetType(), defender);

        var array = typeof(System.Collections.Immutable.ImmutableArray<int>);
        Assert.Null(DefinitionValues.Items(array, DefinitionValues.Collect(array, null)));
        Assert.Empty(DefinitionValues.Items(array, DefinitionValues.Collect(array, []))!);
    }

    private static object Check(Type slot, object value)
    {
        var copy = Rebuild(slot, value)!;
        Assert.Equal(value.GetType(), copy.GetType());
        Assert.True(value.Equals(copy), $"Reconstruction changes the value of {value.GetType().FullName}.");
        SameParts(value, copy);
        return copy;
    }

    private static object? Rebuild(Type slot, object? value)
    {
        Schema.CheckValue(slot, value);
        if (value is null || DefinitionValues.IsScalar(value.GetType()))
            return value;

        var type = value.GetType();
        if (DefinitionValues.Components(type) is { } components)
        {
            var items = DefinitionValues.Items(type, value);
            return DefinitionValues.Collect(type, items?.Select((item, index) =>
                Rebuild(components.Length == 1 ? components[0] : components[index], item)).ToArray());
        }
        var recordSlot = Nullable.GetUnderlyingType(slot) ?? slot;
        var shape = Schema.Get(type);
        Assert.Equal(type, Schema.Resolve(recordSlot, shape.Tag));
        var members = shape.TakeApart(value);
        for (var i = 0; i < members.Length; i++)
            members[i] = Rebuild(shape.Members[i].Type, members[i]);
        return shape.Construct(members);
    }

    private static void SameParts(object? before, object? after)
    {
        if (before is null || after is null)
        {
            Assert.Equal(before, after);
            return;
        }
        var type = before.GetType();
        Assert.Equal(type, after.GetType());
        if (DefinitionValues.IsScalar(type))
        {
            Assert.Equal(before, after);
            return;
        }

        var shape = DefinitionValues.Components(type) is null ? Schema.Get(type) : null;
        var left = shape is null ? DefinitionValues.Items(type, before) : shape.TakeApart(before);
        var right = shape is null ? DefinitionValues.Items(type, after) : shape.TakeApart(after);
        Assert.Equal(left?.Length, right?.Length);
        if (left is null)
            return;
        for (var i = 0; i < left.Length; i++)
            SameParts(left[i], right![i]);
    }
}
