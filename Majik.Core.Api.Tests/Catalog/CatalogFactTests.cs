using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using Majik.Core.CardText;
using Xunit;

namespace Majik.Core.Api.Tests.Catalog;

[Trait("Category", "Guard")]
public sealed class CatalogFactTests : IDisposable
{
    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("majik-catalog-");

    [Fact]
    public void ComparisonFindsChangedMissingAndOrphanFacts_AndUpdateOnlyWritesOnce()
    {
        var one = "row-0123456789ab.tsv";
        var two = "row-123456789abc.tsv";
        var orphan = "row-23456789abcd.tsv";
        var expected = CatalogFacts.Index([(one, "one\n"), (two, "two\n")]);
        var changed = Path.Combine(_folder.FullName, one);
        File.WriteAllText(changed, "tampered\n");
        File.WriteAllText(Path.Combine(_folder.FullName, orphan), "old name\n");

        CatalogFacts.Differences(_folder.FullName, expected).Should()
            .BeEquivalentTo([$"changed {one}", $"missing {two}", $"orphan {orphan}"]);
        CatalogFacts.Write(_folder.FullName, expected);
        CatalogFacts.Differences(_folder.FullName, expected).Should().BeEmpty();

        File.WriteAllText(changed, "one\r\n");
        CatalogFacts.Write(_folder.FullName, expected);
        File.ReadAllText(changed).Should().Be("one\r\n", "LF-equivalent facts never need rewriting");
        var unchanged = Path.Combine(_folder.FullName, two);
        CatalogFacts.Write(_folder.FullName, CatalogFacts.Index([(two, "two\n"), (orphan, "renamed\n")]));
        File.ReadAllText(unchanged).Should().Be("two\n");
        File.Exists(changed).Should().BeFalse();
        File.ReadAllText(Path.Combine(_folder.FullName, orphan)).Should().Be("renamed\n");
    }

    [Theory]
    [InlineData("row-0123456789ab.tsv")]
    [InlineData("ROW-0123456789AB.tsv")]
    [InlineData("../row-0123456789ab.tsv")]
    public void FactPathsRejectDuplicatesCaseCollisionsAndTraversal(string path)
    {
        var index = () => CatalogFacts.Index([("row-0123456789ab.tsv", "one\n"), (path, "two\n")]);
        index.Should().Throw<InvalidOperationException>().WithMessage($"*{path}*");
    }

    [Fact]
    public void OwnerPathsHashExactUtf8Keys()
    {
        var owners = new AbilityCatalog.Owners();
        owners.Add("starts:Equip", 1, "fixture");
        owners.Add("starts:Equip ", 2, "fixture");
        var result = AbilityCatalog.Build(AbilityCatalog.Pool().Where(c => c.Name == "Bonesplitter").ToList(), owners);
        foreach (var (key, issue) in new[] { ("starts:Equip", "#1"), ("starts:Equip ", "#2") })
        {
            var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
            CatalogFacts.Expected(result)[$"owner-{hash}.tsv"].Should().EndWith($"{key}\t{issue}\n");
        }
    }

    [Fact]
    public void IndependentClaimsCombineWithFreshTotalsAndSharedNodeRanking()
    {
        var pool = AbilityCatalog.Pool().ToDictionary(c => c.Name, StringComparer.Ordinal);
        var left = new AbilityCatalog.Owners();
        left.Add("row:" + RowNormaliser.RowId("Flying"), 1, "fixture");
        left.Add("family:prowess", 2, "fixture");
        var first = AbilityCatalog.Build([pool["Storm Crow"], pool["Monastery Swiftspear"]], left);
        var second = AbilityCatalog.Build([pool["Coralhelm Commander"]], new AbilityCatalog.Owners());
        var levelRow = second.Rows.First(r => r.Text.Contains("Flying", StringComparison.Ordinal));
        var right = new AbilityCatalog.Owners();
        right.Add("row:" + levelRow.Id, 3, "fixture");
        second = AbilityCatalog.Build([pool["Coralhelm Commander"]], right);
        left.Add("row:" + levelRow.Id, 3, "fixture");
        var combined = AbilityCatalog.Build([pool["Storm Crow"], pool["Monastery Swiftspear"], pool["Coralhelm Commander"]], left);

        CatalogFacts.Expected(combined).Should().BeEquivalentTo(CatalogFacts.Expected(first)
            .Union(CatalogFacts.Expected(second)).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal));
        combined.Summary.Single(row => row.Metric == AbilityCatalog.CardsPlayable).Total.Should().Be(3);
        var node = combined.Nodes.Single(n => n.Kind == NodeSplitter.Keyword && n.Reading == "Flying");
        node.Cards.Should().Be(2);
        var id = "node:" + node.Id;
        first.Next.Should().NotContain(u => u.Id == id);
        second.Next.Should().NotContain(u => u.Id == id);
        combined.Next.Should().ContainSingle(u => u.Id == id && u.Cards == 2);
    }

    public void Dispose() => _folder.Delete(recursive: true);
}
