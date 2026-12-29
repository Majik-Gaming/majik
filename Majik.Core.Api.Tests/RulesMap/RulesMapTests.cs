using System.Diagnostics;
using FluentAssertions;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.RulesMap;

/// <summary>#5370 — how the map reads a citation, a type, an owners row and a status.</summary>
[Trait("NotAGuard", "Exercises the scan on inline sources and temporary repositories created by the tests.")]
public sealed class RulesMapTests
{
    private static string[] Cited(string line) => [.. RulesMap.CitedIn(line).Order(StringComparer.Ordinal)];

    [Theory]
    [InlineData("// CR 704.5aa", "704.5aa")]
    [InlineData("// CR 704.5x-aa", "704.5aa,704.5x,704.5y,704.5z")]
    [InlineData("_CR 999.1_", "999.1")]
    [InlineData("void Rule715_Chapter()", "715")]
    [InlineData("void Rule704_5aa_Speed()", "704.5aa")]
    [InlineData("// CR 111.10k-p", "111.10k,111.10m,111.10n,111.10p")]
    [InlineData("// CR 712.8–11, 712.12–13.", "712.11,712.12,712.13,712.8")]
    [InlineData("// CR 701.25a, b", "701.25a,701.25b")]
    [InlineData("// rule 712, 713 and 715.2–715.3", "712,713,715.2,715.3")]
    [InlineData("// CR 704.5j: the legend rule", "704.5j")]
    [InlineData("/// Rule 704.5j.", "704.5j")]
    [InlineData("// see rule 614.12a", "614.12a")]
    [InlineData("// SBA 704.5a", "704.5a")]
    [InlineData("public void Rule613_8a_DependencyIsFound()", "613.8a")]
    [InlineData("public void CR704_5j_Legend()", "704.5j")]
    [InlineData("// CR 603.6a/b", "603.6a,603.6b")]
    [InlineData("// CR 704.5a-c", "704.5a,704.5b,704.5c")]
    [InlineData("// CR 603.7c, 603.10a and 400.7", "400.7,603.10a,603.7c")]
    [InlineData("// CR 704.5, 704.6", "704.5,704.6")]
    public void ACitation_IsRead(string line, string expected) => Cited(line).Should().Equal(expected.Split(','));

    [Theory]
    [InlineData("var life = 20.5;")]
    [InlineData("// version 1.2.3 of the card")]
    [InlineData("// CR is short for the rules")]
    [InlineData("// 704.5j without a marker")]
    [InlineData("var x = \"MICR 704.5j\";")]
    public void WhatIsNoCitation_IsNotRead(string line) => Cited(line).Should().BeEmpty();

    [Fact]
    public void OnlyExistingSectionsRulesAndLettersPass()
    {
        var inventory = RulesMap.Scan([("Majik.Core/Example.cs", "// CR 704, 704.5aa, 704.5ab, 999")]);
        RulesMap.CitationProblems(["704.5aa"], inventory).Should().BeEquivalentTo(
            "Majik.Core/Example.cs:1: 704.5ab", "Majik.Core/Example.cs:1: 999");
    }

    [Fact]
    public void ACommentAboveAType_BelongsToThatType_AndNestedTypesToTheirOuterOne()
    {
        string[] lines =
        [
            "namespace X;",
            "/// <summary>CR 704.5a</summary>",
            "public sealed class First",
            "{",
            "    // CR 704.5b",
            "    private sealed class Inner { }",
            "}",
            "",
            "/// <summary>CR 704.5c</summary>",
            "[Something]",
            "public static class Second",
            "{",
            "}",
        ];
        var types = RulesMap.OutermostTypes(lines);
        types.Select(t => t.Name).Should().Equal("First", "Second");
        RulesMap.TypeAt(lines, types, 1, "f").Should().Be("First");
        RulesMap.TypeAt(lines, types, 4, "f").Should().Be("First");
        RulesMap.TypeAt(lines, types, 8, "f").Should().Be("Second");
        RulesMap.TypeAt(["// CR 100.1"], [], 0, "FileName").Should().Be("FileName");
    }

    private static readonly string[] List = ["100.1", "100.1a", "100.1b", "100.2", "704.5", "704.5a", "704.5b", "704.6"];

    [Fact]
    public void AnOwnersRow_NamesARuleItsLetters_ASectionOrARange()
    {
        RulesMap.Named("704.5", List).Rules.Should().Equal("704.5", "704.5a", "704.5b");
        RulesMap.Named("100.1", List).Rules.Should().Equal("100.1", "100.1a", "100.1b");
        RulesMap.Named("100.1a", List).Rules.Should().Equal("100.1a");
        RulesMap.Named("100", List).Rules.Should().Equal("100.1", "100.1a", "100.1b", "100.2");
        RulesMap.Named("100.1a-100.2", List).Rules.Should().Equal("100.1a", "100.1b", "100.2");
        RulesMap.Named("704.5c", List).Problem.Should().Contain("not a rule");
        RulesMap.Named("705", List).Problem.Should().Contain("not a section");
        RulesMap.Named("100.2-100.1", List).Problem.Should().Contain("backwards");
    }

    [Fact]
    public void AnOwnersRow_ThatNamesNoRule_IsAProblem()
    {
        RulesMap.OwnerProblems([new("704.5a", "#1", ""), new("999.9", "#2", ""), new("100.1", "soon", "")], List)
            .Should().HaveCount(2).And.Contain(p => p.Contains("999.9")).And.Contain(p => p.Contains("soon"));
    }

    [Fact]
    public void TheStatus_GoesByWhoCites_AndAnOwnerIsNamedOnlyForAGap()
    {
        var inventory = new RulesMap.Inventory();
        inventory.EngineTypes["100.1"] = new() { ["Game"] = 1 };
        inventory.GameTests.Add("100.1");
        inventory.EngineTypes["100.1a"] = new() { ["Game"] = 2 };
        inventory.GameTests.Add("100.1b");
        inventory.Cards.Add("100.2");
        inventory.EngineTypes["704.5"] = new() { ["A"] = 1, ["B"] = 5, ["C"] = 1, ["D"] = 3 };
        var rows = RulesMap.Build(List, [new("100", "#7", ""), new("704.5", "#8", "")], inventory).ToDictionary(r => r.Rule);
        rows["100.1"].Should().Be(new RulesMap.Row("100.1", RulesMap.Proved, "Game", ""));
        rows["100.1a"].Status.Should().Be(RulesMap.Implemented);
        rows["100.1a"].Owner.Should().Be("#7");
        rows["100.1b"].Status.Should().Be(RulesMap.TestedOnly);
        rows["100.2"].Status.Should().Be(RulesMap.CitedElsewhere);
        rows["704.5"].Mechanism.Should().Be("B; D; A; ...");
        rows["704.5a"].Status.Should().Be(RulesMap.NotStarted);
        rows["704.5a"].Owner.Should().Be("#8");
    }

    [Fact]
    public void ATestPlaysAGame_WhenItHoldsTestsAndUsesTheHarnessOrIsInTheFacadeProject()
    {
        RulesMap.PlaysAGame("Majik.Core.Tests/X.cs", "[Fact] void A() { new TestGame(); }").Should().BeTrue();
        RulesMap.PlaysAGame("Majik.Core.Api.Tests/X.cs", "[ReleaseCardTheory] void A() { }").Should().BeTrue();
        RulesMap.PlaysAGame("Majik.Core.Tests/X.cs", "[Fact] void A() { }").Should().BeFalse();
        RulesMap.PlaysAGame("Majik.Core.Api.Tests/X.cs", "[Theory] void A() { }").Should().BeTrue();
        RulesMap.PlaysAGame("Majik.Core.Api.Tests/X.cs", "[SlicedTheory] void A() { }").Should().BeTrue();
        RulesMap.PlaysAGame("Majik.Core.Api.Tests/X.cs", "static class Helper { }").Should().BeFalse();
    }

    [Fact]
    public void AFile_IsClassifiedByItsPlace()
    {
        RulesMap.KindOf("Majik.Core/Combat/CombatState.cs").Should().Be(RulesMap.Kind.Engine);
        RulesMap.KindOf("Majik.Core.Api/GameFacade.cs").Should().Be(RulesMap.Kind.Engine);
        RulesMap.KindOf("Majik.Core/CardData/Factories/CounterfluxFactory.cs").Should().Be(RulesMap.Kind.Card);
        RulesMap.KindOf("Majik.Core/CardData/OracleSpellBinder.cs").Should().Be(RulesMap.Kind.Engine);
        RulesMap.KindOf("Majik.Bot/Search.cs").Should().Be(RulesMap.Kind.Bot);
        RulesMap.KindOf("Majik.Core.Tests/Rules/X.cs").Should().Be(RulesMap.Kind.Test);
        RulesMap.KindOf("Majik.Core.Api.Tests/RulesMap/RulesMapTests.cs").Should().Be(RulesMap.Kind.None);
    }

    [Fact]
    public void Changes_ReportLossBeforeGainAndKeepSameStatusChangesVisible()
    {
        var before = Map(
            ("Majik.Core/Sole.cs", "// CR 704.5b\nclass Sole;"),
            ("Majik.Core/Remaining.cs", "// CR 704.5, 704.6\nclass Remaining;\n// CR 704.5"),
            ("Majik.Core.Api.Tests/Proof.cs", "// CR 704.5b\nclass Proof { [Fact] void Play() {} }"));
        var after = Map(
            ("Majik.Core/Moved.cs", "// CR 704.5, 704.6, 704.5a\nclass Renamed;"),
            ("Majik.Core.Api.Tests/Proof.cs", "// CR 704.5b\nclass Proof { [Fact] void Play() {} }"));

        var changes = RulesMap.Changes(before, after);
        changes.Select(c => (c.Kind, c.Rule)).Should().Equal(
            ("LOST", "704.5b"), ("GAINED", "704.5a"), ("CHANGED", "704.5"), ("CHANGED", "704.6"));
        changes[0].Before!.Status.Should().Be(RulesMap.Proved);
        changes[0].After!.Status.Should().Be(RulesMap.TestedOnly);
        changes[1].Before!.Status.Should().Be(RulesMap.NotStarted);
        changes[1].After!.Status.Should().Be(RulesMap.Implemented);
        changes[2].Before!.Mechanism.Should().Be("Remaining");
        changes[2].After!.Mechanism.Should().Be("Renamed");
    }

    [Fact]
    public void RemovingOneOfSeveralCitationsOrChangingLineEndings_DoesNotLowerStatus()
    {
        var before = Map(("Majik.Core/Game.cs", "// CR 704.5a\nclass Game;\n// CR 704.5a\n"));
        var after = Map(("Majik.Core/Game.cs", "// CR 704.5a\r\nclass Game;\r\n"));
        RulesMap.Changes(before, after).Should().BeEmpty();
    }

    [Theory]
    [InlineData("704.5b", RulesMap.Implemented)]
    [InlineData("704.5a", RulesMap.Proved)]
    public void BranchesScanIndependentlyAndMergeInEitherOrder(string otherRule, string mergedStatus)
    {
        var root = Directory.CreateTempSubdirectory("rules-map-");
        try
        {
            Git(root, "init", "-b", "main");
            const string inputs = "Majik.Core.Api.Tests/RulesMap";
            foreach (var project in new[] { "Majik.Core", "Majik.Core.Api", "Majik.Bot", "Majik.Core.Tests", "Majik.Core.Api.Tests", "Majik.Bot.Tests" })
                Write(root, $"{project}/Nested/Seed.cs", project == "Majik.Core" ? "// CR 704.6\nclass Seed;" : "class Seed;");
            Write(root, $"{inputs}/rule-numbers.txt", "704.5a\n704.5b\n704.6\n");
            Write(root, $"{inputs}/rule-owners.tsv", "rules\towner\tnote\n704.5b\t#1\tbase owner\n");
            Commit(root, "base");
            Git(root, "switch", "-c", "engine");
            Write(root, "Majik.Core/Engine.cs", "// CR 704.5a\nclass Engine;");
            Commit(root, "engine citation");
            Git(root, "switch", "-c", "proof", "main");
            Write(root, "Majik.Core.Api.Tests/Proof.cs", $"// CR {otherRule}\nclass Proof {{ [Fact] void Play() {{}} }}");
            Commit(root, "test citation");

            var original = RulesMap.Build(Ratchet.BaseAt(root.FullName, "main")!);
            var engine = RulesMap.Build(Ratchet.BaseAt(root.FullName, "engine")!);
            var proof = RulesMap.Build(Ratchet.BaseAt(root.FullName, "proof")!);
            RulesMap.Changes(original, engine).Select(c => c.Rule).Should().Equal("704.5a");
            RulesMap.Changes(original, proof).Select(c => c.Rule).Should().Equal(otherRule);

            Git(root, "merge", "--no-ff", "--no-edit", "engine");
            var forward = RulesMap.Build(Ratchet.WorkingAt(root.FullName));
            Git(root, "switch", "engine");
            Git(root, "merge", "--no-ff", "--no-edit", "proof^1");
            var reverse = RulesMap.Build(Ratchet.WorkingAt(root.FullName));
            forward.Should().Equal(reverse);
            reverse.Single(r => r.Rule == "704.5a").Status.Should().Be(mergedStatus);

            // Main advances while an independent feature remains on its fork point.
            Git(root, "switch", "main");
            Write(root, "Majik.Core/Nested/Seed.cs", "// CR 704.5b\nclass Seed;");
            Commit(root, "main gains one citation and loses another");
            Git(root, "switch", "-c", "stale", "engine^1");
            void CheckComparison(string? revision)
            {
                var current = RulesMap.Build(Ratchet.WorkingAt(root.FullName));
                var comparison = RulesMap.Build(Ratchet.BaseAt(root.FullName, revision)!);
                RulesMap.Changes(comparison, current).Select(c => c.Rule).Should().Equal("704.5a");
            }
            CheckComparison(null);
            Git(root, "switch", "main");
            Git(root, "merge", "--no-ff", "--no-edit", "stale");
            CheckComparison("HEAD^1");

            var prior = RulesMap.Build(Ratchet.BaseAt(root.FullName, "HEAD")!);
            Write(root, $"{inputs}/rule-numbers.txt", "704.5a\n704.5b\n704.7\n");
            Write(root, $"{inputs}/rule-owners.tsv", "rules\towner\tnote\n704.5b\t#2\tnew owner\n");
            var updated = RulesMap.Build(Ratchet.WorkingAt(root.FullName));
            var changes = RulesMap.Changes(prior, updated);
            changes.Select(c => (c.Kind, c.Rule)).Should().Equal(
                ("LOST", "704.6"), ("ADDED", "704.7"), ("CHANGED", "704.5b"));
            changes[0].After.Should().BeNull();
            changes[2].Before!.Owner.Should().Be("#1");
            changes[2].After!.Owner.Should().Be("#2");
            var missing = () => Ratchet.BaseAt(root.FullName, "missing");
            missing.Should().Throw<InvalidOperationException>().WithMessage("*MAJIK_RATCHET_BASE=missing*");
            RulesMap.FormatChanges(Ratchet.BaseAt(root.FullName, "none"), updated).Should().Contain("not compared");
        }
        finally
        {
            // Git object files are read-only on Windows.
            foreach (var file in root.EnumerateFiles("*", SearchOption.AllDirectories))
                file.IsReadOnly = false;
            root.Delete(recursive: true);
        }
    }

    private static IReadOnlyList<RulesMap.Row> Map(params (string Path, string Text)[] sources) =>
        RulesMap.Build(List, [], RulesMap.Scan(sources));

    private static void Write(DirectoryInfo root, string relative, string text)
    {
        var path = Path.Combine(root.FullName, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private static void Commit(DirectoryInfo root, string message)
    {
        Git(root, "add", ".");
        Git(root, "commit", "-m", message);
    }

    private static void Git(DirectoryInfo root, params string[] args)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = root.FullName, RedirectStandardOutput = true, RedirectStandardError = true,
            UseShellExecute = false, CreateNoWindow = true,
        };
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add("user.name=Test");
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add("user.email=test@example.invalid");
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add("commit.gpgsign=false");
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add("core.autocrlf=false");
        foreach (var arg in args) start.ArgumentList.Add(arg);
        using var git = Process.Start(start)!;
        var stdout = git.StandardOutput.ReadToEndAsync();
        var stderr = git.StandardError.ReadToEndAsync();
        git.WaitForExit();
        git.ExitCode.Should().Be(0, "git {0} must succeed. {1}{2}",
            string.Join(' ', args), stdout.GetAwaiter().GetResult(), stderr.GetAwaiter().GetResult());
    }
}
