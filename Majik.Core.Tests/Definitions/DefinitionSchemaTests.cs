using Majik.Core.Definitions;
using Majik.Core.Definitions.Metadata;
using Majik.Core.Definitions.Storage;
using Xunit;

namespace Majik.Core.Tests.Definitions;

/// <summary>Plants definition types in a separate type universe and checks how schema binding fails.</summary>

[Trait("Category", "Guard")]
public sealed class DefinitionSchemaTests
{
    [Theory]
    [InlineData(typeof(NoConstructor), "construction")]
    [InlineData(typeof(Ambiguous), "construction")]
    [InlineData(typeof(Uncovered), "Extra")]
    [InlineData(typeof(WithDelegate), "Operation")]
    [InlineData(typeof(WithOutsider), "State")]
    public void InvalidShapesAreRefusedByName(Type type, string problem)
    {
        var schema = new DefinitionSchema([type]);
        var error = Assert.Throws<InvalidOperationException>(() => schema.Get(type));
        Assert.Contains(type.Name, error.Message, StringComparison.Ordinal);
        Assert.Contains(problem, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void OnlyTypesInTheClosedSetCanBeResolved()
    {
        var schema = new DefinitionSchema([typeof(Ordinary)]);
        Assert.Throws<InvalidOperationException>(() => schema.Get(typeof(Outsider)));
        Assert.Throws<InvalidOperationException>(() => schema.Resolve(typeof(IDefinitionData), typeof(Ordinary).FullName!));
        Assert.Throws<InvalidOperationException>(() => schema.Resolve(typeof(object), nameof(Ordinary)));
    }

    [Fact]
    public void ATagMustBeUniqueWithinItsSlot()
    {
        var schema = new DefinitionSchema([typeof(SchemaTagFixture.Same), typeof(SchemaFixtureB.SchemaTagFixture.Same)]);
        var error = Assert.Throws<InvalidOperationException>(() => schema.Resolve(typeof(IDefinitionData), "SchemaTagFixture.Same"));
        Assert.Contains(typeof(SchemaTagFixture.Same).FullName!, error.Message, StringComparison.Ordinal);
        Assert.Contains(typeof(SchemaFixtureB.SchemaTagFixture.Same).FullName!, error.Message, StringComparison.Ordinal);
        Assert.Equal(typeof(SchemaTagFixture.Same), schema.Resolve(typeof(SchemaTagFixture.Same), "SchemaTagFixture.Same"));
    }

    [Fact]
    public void TagsDifferingOnlyInCaseFailTheRosterAudit()
    {
        var schema = new DefinitionSchema([typeof(SchemaTagFixture.Same), typeof(SchemaTagFixture.sAme)]);
        var error = Assert.Throws<InvalidOperationException>(() => schema.Tags(typeof(IDefinitionData)));
        Assert.Contains(typeof(SchemaTagFixture.Same).FullName!, error.Message, StringComparison.Ordinal);
        Assert.Contains(typeof(SchemaTagFixture.sAme).FullName!, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task APrivatePositionalRecordGetsOnePlanEvenWhenFirstUsedConcurrently()
    {
        var schema = new DefinitionSchema([typeof(Ordinary)]);
        Assert.Contains(typeof(Ordinary), (IReadOnlySet<Type>)schema.Types);
        using var ready = new Barrier(2);
        var plans = await Task.WhenAll(Task.Run(GetTogether), Task.Run(GetTogether));
        Assert.Same(plans[0], plans[1]);
        var value = new Ordinary(2);
        Assert.Equal(value, plans[0].Construct(plans[0].TakeApart(value)));

        DefinitionShape GetTogether()
        {
            ready.SignalAndWait();
            return schema.Get(typeof(Ordinary));
        }
    }

    [Fact]
    public void AnExplicitSingletonKeepsItsIdentity()
    {
        var shape = new DefinitionSchema([typeof(Singleton)]).Get(typeof(Singleton));
        Assert.Same(Singleton.Only, shape.Construct(shape.TakeApart(Singleton.Only)));
    }

    [Fact]
    public void DefaultsComeFromTheConstructorAndItsInitializers()
    {
        var schema = new DefinitionSchema([typeof(Defaulted)]);
        var shape = schema.Get(typeof(Defaulted));
        var value = new Defaulted(8) { Label = "edited", Required = true };
        var defaults = shape.Defaults(shape.TakeApart(value));

        Assert.Equal(3, defaults[nameof(Defaulted.Number)]);
        Assert.Equal("8", defaults[nameof(Defaulted.Label)]);
        Assert.False(defaults.ContainsKey(nameof(Defaulted.Required)));

        var supplied = new Dictionary<string, object?> { [nameof(Defaulted.Required)] = true };
        Assert.Equal(new Defaulted { Required = true }, shape.Construct(supplied));
        supplied.Clear();
        Assert.Throws<InvalidOperationException>(() => shape.Construct(supplied));
    }

    [Fact]
    public void MembersStandInConstructorOrderAndKnowWhetherNullIsAllowed()
    {
        var schema = new DefinitionSchema([typeof(Defaulted), typeof(Annotated)]);
        Assert.Equal([nameof(Defaulted.Number), nameof(Defaulted.Label), nameof(Defaulted.Required)],
            schema.Get(typeof(Defaulted)).Members.Select(m => m.Name));
        Assert.Equal([("Text", false), ("Note", true), ("Kept", false), ("Later", true)],
            schema.Get(typeof(Annotated)).Members.Select(m => (m.Name, m.AllowsNull)));
    }

    [Fact]
    public void AProjectionCanTakeTheNameOfTheMembersItReplaces()
    {
        var shape = new DefinitionSchema([typeof(Paired)]).Get(typeof(Paired));
        var member = Assert.Single(shape.Members);
        Assert.Equal(nameof(Paired.Steps), member.Name);
        Assert.Equal(typeof(Seq<(int, string)>), member.Type);

        var value = new Paired(Seq.Of(1, 2), Seq.Of("and", "then"));
        Assert.Equal(value, shape.Construct(shape.TakeApart(value)));
    }

    private sealed record Annotated(string Text, string? Note = null) : IDefinitionData
    {
        public string? Later { get; init; }
        public string Kept { get; init; } = "";
    }

    private sealed record Paired(
        [property: DefinitionDerived("Read from the pairs.")] Seq<int> Steps,
        [property: DefinitionDerived("Read from the pairs.")] Seq<string> Words) : IDefinitionData
    {
        [DefinitionMember(nameof(Steps))]
        private Seq<(int, string)> Pairs => new(Steps.Zip(Words));

        [DefinitionConstructor]
        private static Paired FromPairs(Seq<(int Step, string Word)> steps) =>
            new(new Seq<int>(steps.Select(s => s.Step)), new Seq<string>(steps.Select(s => s.Word)));
    }

    private sealed record Defaulted(int Number = 3) : IDefinitionData
    {
        public string Label { get; init; } = Number.ToString(System.Globalization.CultureInfo.InvariantCulture);
        public required bool Required { get; init; }
    }

    private sealed record Ordinary(int Value) : IDefinitionData;
    private sealed record NoConstructor : IDefinitionData { private NoConstructor() { } }
    private sealed record Ambiguous(int Value, int Count) : IDefinitionData
    {
        public Ambiguous(int value) : this(value, 0) { }
        public int Count { get; init; } = Count;
    }
    private sealed record Uncovered(int Value) : IDefinitionData { public int Extra { get; } = Value + 1; }
    private sealed record WithDelegate(Action Operation) : IDefinitionData;
    private sealed record WithOutsider(Outsider State) : IDefinitionData;
    private sealed class Outsider;
    private sealed class Singleton : IDefinitionData
    {
        private Singleton() { }
        [DefinitionConstructor]
        public static Singleton Only { get; } = new();
    }
}

internal static class SchemaTagFixture
{
    internal sealed record Same : IDefinitionData;
    internal sealed record sAme : IDefinitionData;
}
