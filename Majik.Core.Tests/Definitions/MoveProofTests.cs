using FluentAssertions;
using Majik.Core.Tests.Definitions.Cases;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Tests.Definitions;

/// <summary>One-off proof for #6085 (removed by the next commit): the old list and the new cases agree.</summary>
[Trait("Category", "Guard")]
public sealed class MoveProofTests(ITestOutputHelper output)
{
    [Fact]
    public void TheOldListAndTheNewCases_AreTheSameRecordsWithTheSameValues()
    {
        var old = OldMakers.Makers;
        var cases = DefinitionCases.All;
        output.WriteLine($"old rows: {old.Length}, old distinct types: {old.Select(m => m.Type).Distinct().Count()}, new cases: {cases.Count}");

        old.Select(m => m.Type).Distinct().Count().Should().Be(old.Length, "one row a type");
        var added = cases.Keys.Except(old.Select(m => m.Type)).Select(t => t.Name).Order().ToList();
        output.WriteLine("types with a case that had no row: " + string.Join(", ", added));
        old.Select(m => m.Type).Except(cases.Keys).Should().BeEmpty("every old type has a case");
        added.Should().BeEquivalentTo("Draw", "PlusOnePlusOneCounter", "MeldPair", "SelectedFaces", "PredefinedToken");

        foreach (var (type, make) in old)
        {
            var (a, b, c, d) = (make(), make(), cases[type].Example(), cases[type].Example());
            a.GetType().Should().Be(type, "the old row's type");
            c.GetType().Should().Be(type, "the new case's type");
            a.Equals(c).Should().BeTrue(type.Name);
            c.Equals(a).Should().BeTrue(type.Name);
            a.GetHashCode().Should().Be(c.GetHashCode(), type.Name);
            a.ToString().Should().Be(c.ToString(), type.Name);
            ReferenceEquals(a, b).Should().Be(ReferenceEquals(c, d), $"{type.Name}: one instance or new ones, as before");
            ReferenceEquals(a, b).Should().Be(cases[type].OneInstance, type.Name);
            a.Equals(b).Should().BeTrue();
            c.Equals(d).Should().BeTrue();
        }

        output.WriteLine($"compared {old.Length} records: type, Equals both ways, hash code, ToString, instance identity");
    }
}
