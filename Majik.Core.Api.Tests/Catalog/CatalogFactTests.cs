using FluentAssertions;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Api.Tests.Families.Fixtures;
using Majik.Core.CardText;
using Xunit;

namespace Majik.Core.Api.Tests.Catalog;

[Trait("Category", "Guard")]
public sealed class CatalogFactTests : IDisposable
{
    private static readonly Scenario[] AllScenarios = Enum.GetValues<Scenario>();

    private readonly DirectoryInfo _folder = Directory.CreateTempSubdirectory("majik-catalog-");

    private static AuditedFamily Family(string id) => new(id,
        new FamilyInfo { Rules = ["CR 119.3"], Form = ProofForm.Scenarios }, ProofRunner.For(new GainLifeFixtureProof()));

    /// <summary>The facts of the fixture families when the pull request proves <paramref name="proved"/> and nothing else.</summary>
    private static Dictionary<string, string> Facts(string[] registered, params string[] proved) => CatalogFacts.Expected(
        registered, [.. registered.Select(Family)],
        [.. proved.SelectMany(id => AllScenarios.Select(s => new ProofCell(id, s, "", null, $"{id}.{s}")))],
        _ => (true, ""));

    [Fact]
    public void ComparisonFindsChangedMissingAndOrphanFacts_AndUpdateOnlyWritesOnce()
    {
        var one = "family-one.tsv";
        var two = "family-two.tsv";
        var orphan = "family-three.tsv";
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
    [InlineData("family-one.tsv")]
    [InlineData("FAMILY-ONE.tsv")]
    [InlineData("../family-one.tsv")]
    [InlineData("../partition-one--6162.tsv")]
    [InlineData("partition-one--not-encoded.tsv")]
    [InlineData("row-0123456789ab.tsv")]
    [InlineData("node-0123456789ab-flying.tsv")]
    [InlineData("owner-0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef.tsv")]
    public void FactPathsRejectDuplicatesCaseCollisionsTraversalAndFilesOfOtherKinds(string path)
    {
        var index = () => CatalogFacts.Index([("family-one.tsv", "one\n"), (path, "two\n")]);
        index.Should().Throw<InvalidOperationException>().WithMessage($"*{path}*");
    }

    [Fact]
    public void AFamilyFileCarriesOnlyWhatTheFamilySaysOfItself()
    {
        var facts = Facts(["fixture-a"], "fixture-a");
        facts.Should().ContainSingle().Which.Should().Be(new KeyValuePair<string, string>("family-fixture-a.tsv",
            "family\tstanding\tcells\texclusions\tblocks\nfixture-a\tfamily proved\t6/6\t0\t-\n"));
    }

    // The replay of #6549 with #6550: one pull request proves a family, another proves a different one. Merging the facts
    // file by file, in either order, gives the facts of both together, and neither side edits a file the other edits.
    [Fact]
    public void TwoPullRequestsThatProveDifferentFamilies_MergeFileByFileToTheFactsOfBoth()
    {
        string[] registered = ["fixture-a", "fixture-b"];
        var main = Facts(registered);
        var first = Facts(registered, "fixture-a");
        var second = Facts(registered, "fixture-b");
        var both = Facts(registered, "fixture-a", "fixture-b");

        first.Should().NotEqual(main);
        second.Should().NotEqual(main);
        var touchedByFirst = main.Keys.Where(k => main[k] != first[k]).ToList();
        var touchedBySecond = main.Keys.Where(k => main[k] != second[k]).ToList();
        touchedByFirst.Should().BeEquivalentTo(["family-fixture-a.tsv"]);
        touchedBySecond.Should().BeEquivalentTo(["family-fixture-b.tsv"]);
        touchedByFirst.Intersect(touchedBySecond).Should().BeEmpty("no file changes on both sides");

        foreach (var (ours, theirs) in new[] { (first, second), (second, first) })
        {
            var merged = main.Keys.ToDictionary(k => k, k => ours[k] != main[k] ? ours[k] : theirs[k]);
            merged.Should().BeEquivalentTo(both);
        }
    }

    [Fact]
    public void TwoNewPartitionsMergeInEitherOrderWithoutEditingTheFamilyFile()
    {
        const string id = "fixture-a";
        const string root = "base";
        const string firstPartition = "linked+threshold";
        const string secondPartition = "linked-threshold";

        var main = FactsOf(root);
        var first = FactsOf(root, firstPartition);
        var second = FactsOf(root, secondPartition);
        var both = FactsOf(root, firstPartition, secondPartition);

        first.Where(fact => main.ContainsKey(fact.Key)).Should().BeEquivalentTo(main);
        second.Where(fact => main.ContainsKey(fact.Key)).Should().BeEquivalentTo(main);
        var addedByFirst = first.Keys.Except(main.Keys).Should().ContainSingle().Which;
        var addedBySecond = second.Keys.Except(main.Keys).Should().ContainSingle().Which;
        addedByFirst.Should().NotBe(addedBySecond);

        foreach (var (ours, theirs) in new[] { (first, second), (second, first) })
        {
            var merged = ours.Concat(theirs.Where(fact => !main.ContainsKey(fact.Key)));
            CatalogFacts.Index(merged.Select(fact => (fact.Key, fact.Value))).Should().BeEquivalentTo(both);
        }

        Dictionary<string, string> FactsOf(params string[] partitions)
        {
            var family = Family(id);
            family = family with { Info = family.Info with { Partitions = partitions } };
            var cells = partitions.SelectMany(p => AllScenarios.Select(s => new ProofCell(id, s, p, null, $"game.{p}.{s}")));
            return CatalogFacts.Expected([id], [family], [.. cells], _ => (true, ""), id);
        }
    }

    [Fact]
    public void PartitionFactsKeepMissingGamesAndExclusionsDistinct()
    {
        const string id = "fixture-a";
        const string partition = "damage";
        var family = Family(id);
        family = family with
        {
            Info = family.Info with
            {
                Partitions = [partition],
                Exclusions = [new(Scenario.Replacement, "No replacement in these games.", partition)],
            },
        };
        var cells = AllScenarios.Select(s => new ProofCell(id, s, partition, null, $"game.{s}")).ToArray();
        var valid = CatalogFacts.Expected([id], [family], cells, _ => (true, ""), id);
        var weakened = CatalogFacts.Expected([id], [family], cells, name => (name != "game.Baseline", ""), id);
        var file = PartitionCatalogFacts.FileName(id, partition);

        valid[file].Should().Contain("\tBaseline\tpassed\tgame.Baseline\t-\n")
            .And.Contain("\tReplacement\texcluded\t-\tNo replacement in these games.\n");
        weakened[file].Should().Contain("\tBaseline\tmissing\t-\t-\n");
        CatalogFacts.Write(_folder.FullName, valid);
        CatalogFacts.Differences(_folder.FullName, weakened).Should().Contain($"changed {file}");
        File.Delete(Path.Combine(_folder.FullName, file));
        CatalogFacts.Differences(_folder.FullName, valid).Should().Contain($"missing {file}");
        File.WriteAllText(Path.Combine(_folder.FullName, PartitionCatalogFacts.FileName(id, "old")), "old\n");
        CatalogFacts.Differences(_folder.FullName, valid).Should().Contain($"orphan {PartitionCatalogFacts.FileName(id, "old")}");
    }

    [Fact]
    public void ACellTakenFromAFamilyWhileKeepingItsOldFactChangesThatFile()
    {
        string[] registered = ["fixture-a"];
        CatalogFacts.Write(_folder.FullName, Facts(registered, "fixture-a"));
        var weakened = CatalogFacts.Expected(registered, [Family("fixture-a")],
            [.. AllScenarios.Skip(1).Select(s => new ProofCell("fixture-a", s, "", null, $"fixture-a.{s}"))], _ => (true, ""));

        CatalogFacts.Differences(_folder.FullName, weakened).Should().BeEquivalentTo(["changed family-fixture-a.tsv"]);
    }

    [Fact]
    public void ANewFamilyWithoutAFileIsMissing_AndARemovedFamilyWithOneIsAnOrphan()
    {
        CatalogFacts.Write(_folder.FullName, Facts(["fixture-a", "fixture-b"]));

        CatalogFacts.Differences(_folder.FullName, Facts(["fixture-a", "fixture-b", "fixture-c"])).Should()
            .BeEquivalentTo(["missing family-fixture-c.tsv"]);
        CatalogFacts.Differences(_folder.FullName, Facts(["fixture-a"])).Should()
            .BeEquivalentTo(["orphan family-fixture-b.tsv"]);
    }

    [Fact]
    public void FilesOfTheRetiredKindsAreOrphans_AndTheWriterDeletesThem()
    {
        var facts = Facts(["fixture-a"], "fixture-a");
        CatalogFacts.Write(_folder.FullName, facts);
        string[] retired = ["row-0123456789ab.tsv", "node-0123456789ab-flying.tsv",
            "owner-0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef.tsv"];
        foreach (var name in retired) File.WriteAllText(Path.Combine(_folder.FullName, name), "old\n");

        CatalogFacts.Differences(_folder.FullName, facts).Should().BeEquivalentTo(retired.Select(n => $"orphan {n}"));
        CatalogFacts.Write(_folder.FullName, facts);
        CatalogFacts.Differences(_folder.FullName, facts).Should().BeEmpty();
        Directory.EnumerateFiles(_folder.FullName).Select(Path.GetFileName).Should().BeEquivalentTo(["family-fixture-a.tsv"]);
    }

    [Fact]
    public void EveryRegisteredLineFamilyHasAFile()
    {
        var names = FamilyRegistry.LineFamilies.Select(f => $"family-{f.Name}.tsv");
        var triggeredPartitions = FamilyRegistry.LineFamilies.Single(f => f.Name == "triggered").Info.Partitions
            .Select(partition => PartitionCatalogFacts.FileName("triggered", partition));
        CatalogFacts.Expected().Keys.Should().BeEquivalentTo(names.Concat(triggeredPartitions));
    }

    public void Dispose() => _folder.Delete(recursive: true);
}
