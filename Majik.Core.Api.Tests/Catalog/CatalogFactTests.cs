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
        var main = Partitioned(["base", "other"]);
        var first = Partitioned(["base", "other", "linked+threshold"]);
        var second = Partitioned(["base", "other", "linked-threshold"]);
        var both = Partitioned(["base", "other", "linked+threshold", "linked-threshold"]);

        first.Where(fact => main.ContainsKey(fact.Key)).Should().BeEquivalentTo(main, "the family file is not edited");
        second.Where(fact => main.ContainsKey(fact.Key)).Should().BeEquivalentTo(main);
        first.Keys.Except(main.Keys).Should().ContainSingle();
        second.Keys.Except(main.Keys).Should().ContainSingle().Which.Should().NotBe(first.Keys.Except(main.Keys).Single());

        foreach (var (ours, theirs) in new[] { (first, second), (second, first) })
        {
            Merge(main, ours, theirs, out var conflicts).Should().BeEquivalentTo(both);
            conflicts.Should().BeEmpty();
        }
    }

    [Fact]
    public void AFamilyWithOnePartitionKeepsOneFile_AndItsSecondPartitionSplitsIt()
    {
        var one = Partitioned(["base"]);
        var two = Partitioned(["base", "added"]);

        one.Should().ContainSingle().Which.Value.Should().Contain("\t6/6\t0\t");
        two.Keys.Should().BeEquivalentTo(
            ["family-fixture-a.tsv", PartitionCatalogFacts.FileName("fixture-a", "base"), PartitionCatalogFacts.FileName("fixture-a", "added")]);
        two["family-fixture-a.tsv"].Should().Contain("\tper partition\tper partition\t");

        // A pull request that added a game to the one partition changed the family file too: the merge does not take a side.
        var lost = Partitioned(["base"], lacking: ("base", Scenario.Baseline));
        Merge(one, two, lost, out var conflicts);
        conflicts.Should().Equal("family-fixture-a.tsv");
    }

    [Fact]
    public void TwoSidesThatAddAGameToOneCellChangeTheSameLine()
    {
        var main = Partitioned(["base", "other"]);
        var first = Partitioned(["base", "other"], extra: "first");
        var second = Partitioned(["base", "other"], extra: "second");

        Merge(main, first, second, out var conflicts);

        conflicts.Should().Equal(PartitionCatalogFacts.FileName("fixture-a", "base"));
    }

    [Fact]
    public void ACellLostFromAPartitionFailsTheGuard()
    {
        CatalogFacts.Write(_folder.FullName, Partitioned(["base", "other"]));

        CatalogFacts.Differences(_folder.FullName, Partitioned(["base", "other"], lacking: ("other", Scenario.Copy)))
            .Should().Contain($"changed {PartitionCatalogFacts.FileName("fixture-a", "other")}");
    }

    [Fact]
    public void AFamilyWideExclusionOnOneSideAndANewPartitionOnTheOtherLeaveAStaleFact()
    {
        var main = Partitioned(["base", "other"]);
        var excluding = Partitioned(["base", "other"], excluded: Scenario.Replacement);
        var adding = Partitioned(["base", "other", "added"]);
        var truth = Partitioned(["base", "other", "added"], excluded: Scenario.Replacement);

        CatalogFacts.Write(_folder.FullName, Merge(main, excluding, adding, out var conflicts));

        conflicts.Should().BeEmpty("the two sides edit different files");
        CatalogFacts.Differences(_folder.FullName, truth)
            .Should().Equal($"changed {PartitionCatalogFacts.FileName("fixture-a", "added")}");
    }

    [Fact]
    public void ARenamedPartitionLeavesNoOrphan()
    {
        CatalogFacts.Write(_folder.FullName, Partitioned(["base", "old"]));
        var renamed = Partitioned(["base", "new"]);

        CatalogFacts.Differences(_folder.FullName, renamed).Should().BeEquivalentTo(
            [$"missing {PartitionCatalogFacts.FileName("fixture-a", "new")}", $"orphan {PartitionCatalogFacts.FileName("fixture-a", "old")}"]);
        CatalogFacts.Write(_folder.FullName, renamed);
        CatalogFacts.Differences(_folder.FullName, renamed).Should().BeEmpty();
    }

    /// <summary>The facts of one fixture family with these partitions, each proved in every scenario.</summary>
    private static Dictionary<string, string> Partitioned(string[] partitions, string? extra = null,
        (string Partition, Scenario Scenario)? lacking = null, Scenario? excluded = null)
    {
        const string id = "fixture-a";
        var family = Family(id);
        family = family with
        {
            Info = family.Info with
            {
                Partitions = partitions,
                Exclusions = excluded is { } out_ ? [new(out_, "CR 614.1: no replacement applies.")] : [],
            },
        };
        List<ProofCell> cells =
        [
            .. partitions.SelectMany(p => AllScenarios.Select(s => new ProofCell(id, s, p, null, $"game.{p}.{s}")))
                .Where(c => lacking != (c.Partition, c.Scenario)),
        ];
        if (extra is not null) cells.Add(new(id, Scenario.Baseline, partitions[0], null, $"game.{extra}"));
        return CatalogFacts.Expected([id], [family], cells, _ => (true, ""));
    }

    /// <summary>A merge file by file, as git's: a file only one side changed takes that side; both changing it differently
    /// is a conflict (ours is kept).</summary>
    private static Dictionary<string, string> Merge(IReadOnlyDictionary<string, string> main,
        IReadOnlyDictionary<string, string> ours, IReadOnlyDictionary<string, string> theirs, out List<string> conflicts)
    {
        var merged = new Dictionary<string, string>(StringComparer.Ordinal);
        conflicts = [];
        foreach (var name in main.Keys.Union(ours.Keys).Union(theirs.Keys))
        {
            var (was, mine, yours) = (main.GetValueOrDefault(name), ours.GetValueOrDefault(name), theirs.GetValueOrDefault(name));
            if (mine != was && yours != was && mine != yours) conflicts.Add(name);
            var result = mine != was ? mine : yours;
            if (result is not null) merged.Add(name, result);
        }
        return merged;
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
                Partitions = [partition, "other"],
                Exclusions = [new(Scenario.Replacement, "No replacement in these games.", partition)],
            },
        };
        var cells = AllScenarios.Select(s => new ProofCell(id, s, partition, null, $"game.{s}")).ToArray();
        var valid = CatalogFacts.Expected([id], [family], cells, _ => (true, ""));
        var weakened = CatalogFacts.Expected([id], [family], cells, name => (name != "game.Baseline", ""));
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
        var partitions = FamilyRegistry.LineFamilies
            .Where(f => f.Info is { Form: ProofForm.Scenarios, Partitions.Count: > 1 })
            .SelectMany(f => f.Info.Partitions.Select(p => PartitionCatalogFacts.FileName(f.Name, p)))
            .ToList();
        partitions.Should().Contain(PartitionCatalogFacts.FileName("spell-instruction",
            FamilyRegistry.LineFamily("spell-instruction").Info.Partitions[0]));
        CatalogFacts.Expected().Keys.Should().BeEquivalentTo(names.Concat(partitions));
    }

    public void Dispose() => _folder.Delete(recursive: true);
}
