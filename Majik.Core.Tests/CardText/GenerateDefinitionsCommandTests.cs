using FluentAssertions;
using Majik.Console.Commands;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Definitions.Storage;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardText;

/// <summary>#5893 — the <c>generate-definitions</c> command, run over a folder of its own.</summary>
[Trait("NotAGuard", "tests of the command over a temporary folder of its own")]
public sealed class GenerateDefinitionsCommandTests : IDisposable
{
    private readonly GeneratedFolder _generated = new();

    private string _folder => _generated.Path;

    public void Dispose() => _generated.Dispose();

    private (int Exit, string Output) Run(params string[] args) => _generated.Run(args);

    private string Read(string file) => _generated.Read(file);

    [Fact]
    public void ANamedCard_IsWritten_AndASecondRunChangesNothing()
    {
        var first = Run("--card", "Balduvian Bears");
        first.Exit.Should().Be(0, first.Output);
        first.Output.Should().Contain("Balduvian Bears").And.Contain("1 written");
        var file = GeneratedDefinitionTestFiles.FileName("BalduvianBears");
        var text = Read(file);

        var again = Run("--card", "Balduvian Bears");

        again.Exit.Should().Be(0, again.Output);
        again.Output.Should().Contain("0 written").And.Contain("1 unchanged");
        Read(file).Should().Be(text);
        Run("--existing", "--check").Exit.Should().Be(0);
    }

    private const string DataFile = "BalduvianBears.def.json";

    private (int Exit, string Output) RunData(params string[] args) => Run(["--form", "data", .. args]);
    private (int Exit, string Output) RunCSharp(params string[] args) => Run(["--form", "cs", .. args]);

    [Fact]
    public void DataCanBeWrittenCheckedAndRewritten()
    {
        var first = RunData("--card", "Balduvian Bears");
        first.Exit.Should().Be(0, first.Output);
        var text = Read(DataFile);
        RunData("--existing", "--check").Exit.Should().Be(0);
        RunData("--card", "Balduvian Bears").Output.Should().Contain("1 unchanged");
        Read(DataFile).Should().Be(text);
    }

    [Theory]
    [InlineData("power", " 99")]
    [InlineData("supertypes", " []")]
    [InlineData("", "")]
    public void ReadableNoncanonicalDataFailsCheckAndIsRewritten(string member, string value)
    {
        RunData("--card", "Balduvian Bears").Exit.Should().Be(0);
        var path = Path.Combine(_folder, DataFile);
        var canonical = Read(DataFile);
        var changed = member switch
        {
            "power" => canonical.Replace("\"power\": 2", "\"power\":" + value, StringComparison.Ordinal),
            "supertypes" => canonical.Replace("\"power\": 2", "\"supertypes\":" + value + ", \"power\": 2", StringComparison.Ordinal),
            _ => canonical.Replace("\n", "\r\n", StringComparison.Ordinal),
        };
        changed.Should().NotBe(canonical);
        _ = DefinitionText.Read(System.Text.Encoding.UTF8.GetBytes(changed), "BalduvianBears", "Balduvian Bears");
        File.WriteAllText(path, changed);

        var check = RunData("--existing", "--check");

        check.Exit.Should().Be(1);
        check.Output.Should().Contain("differs").And.Contain("Balduvian Bears");
        Read(DataFile).Should().Be(changed);
        RunData("--existing").Exit.Should().Be(0);
        Read(DataFile).Should().Be(canonical);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheActiveWriterCanRefreshAFileWhoseOldRecordShapeNoLongerReads(bool existing)
    {
        Run("--card", "Balduvian Bears").Exit.Should().Be(0);
        var canonical = Read(DataFile);
        var edited = canonical.Replace("\"power\":", "\"removedPower\":", StringComparison.Ordinal);
        edited.Should().NotBe(canonical);
        File.WriteAllText(Path.Combine(_folder, DataFile), edited);
        Assert.Throws<FormatException>(() =>
            DefinitionText.Read(System.Text.Encoding.UTF8.GetBytes(edited), "BalduvianBears", "Balduvian Bears"));

        string[] selection = existing ? ["--existing"] : ["--card", "Balduvian Bears"];
        var check = Run([.. selection, "--check"]);
        check.Exit.Should().Be(1, check.Output);
        check.Output.Should().Contain("differs").And.Contain(DataFile);
        Read(DataFile).Should().Be(edited);
        var write = Run(selection);
        write.Exit.Should().Be(0, write.Output);
        Read(DataFile).Should().Be(canonical);
    }

    [Fact]
    public void DataMovesFromAnOldClassKeyAndCheckReportsBothPaths()
    {
        var written = RunData("--card", "Balduvian Bears");
        written.Exit.Should().Be(0, written.Output);
        const string oldFile = "OldBears.def.json";
        File.WriteAllText(Path.Combine(_folder, oldFile), Read(DataFile).Replace("BalduvianBears", "OldBears", StringComparison.Ordinal));
        File.Delete(Path.Combine(_folder, DataFile));

        var check = RunData("--existing", "--check");
        check.Exit.Should().Be(1);
        check.Output.Should().Contain(oldFile).And.Contain(DataFile);
        Directory.GetFiles(_folder).Select(Path.GetFileName).Should().Equal(oldFile);

        RunData("--existing").Exit.Should().Be(0);
        Directory.GetFiles(_folder).Select(Path.GetFileName).Should().Equal(DataFile);
    }

    [Theory]
    [InlineData("Stray.def.json", "{}")]
    [InlineData("BalduvianBears.cs", "public const string CardName = \"Balduvian Bears\";")]
    [InlineData("Alias.def.json", null)]
    public void AStrayOrDuplicatePreventsAnyChanges(string extra, string? contents)
    {
        RunData("--card", "Balduvian Bears").Exit.Should().Be(0);
        var canonical = Read(DataFile);
        File.WriteAllText(Path.Combine(_folder, extra), contents ?? canonical.Replace("BalduvianBears", "Alias", StringComparison.Ordinal));

        var run = RunData("--card", "Wind Drake");
        run.Exit.Should().Be(1);
        run.Output.Should().Contain(extra);
        Directory.GetFiles(_folder).Select(Path.GetFileName).Should().BeEquivalentTo(DataFile, extra);
        Read(DataFile).Should().Be(canonical);
    }

    [Fact]
    public void AFileWithTheOtherCardsNameInItsHeaderFails()
    {
        RunData("--card", "Balduvian Bears", "--card", "Wind Drake").Exit.Should().Be(0);
        File.WriteAllText(Path.Combine(_folder, DataFile), Read(DataFile).Replace("Balduvian Bears", "Wind Drake", StringComparison.Ordinal));

        var run = RunData("--existing");
        run.Exit.Should().Be(1);
        run.Output.Should().Contain("Wind Drake").And.Contain(DataFile);
    }

    [Fact]
    public void TheAlternateFormRequiresAnOutputOutsideTheRepository()
    {
        using var output = new StringWriter();
        var alternate = DefinitionOutput.ActiveForm == DefinitionForm.Data ? "cs" : "data";
        var request = new[] { "--card", "Balduvian Bears", "--form", alternate };
        GenerateDefinitionsCommand.Run(request, output).Should().Be(2);
        GenerateDefinitionsCommand.Run([.. request, "--out", Majik.TestSupport.Ratchet.RepoRoot()], output).Should().Be(2);
        output.ToString().Should().Contain("--out outside the repository");
    }

    [Fact]
    public void TheDataReportMatchesStdoutAndCheckWritesNothing()
    {
        var file = Path.Combine(_folder, "report.txt");
        var check = RunData("--card", "Balduvian Bears", "--check", "--report", file);
        check.Exit.Should().Be(1);
        check.Output.Should().Contain("Balduvian Bears");
        Directory.GetFiles(_folder).Should().BeEmpty();

        var run = RunData("--card", "Balduvian Bears", "--report", file);
        run.Exit.Should().Be(0, run.Output);
        File.ReadAllText(file).Should().Be(run.Output);
    }

    [Fact]
    public void ExistingRemovesADataFileOfACardThatNoLongerGenerates()
    {
        const string name = "Polluted Delta";
        const string key = "PollutedDelta";
        var path = Path.Combine(_folder, key + DefinitionOutput.DataSuffix);
        File.WriteAllBytes(path, DefinitionText.Write(key, CardDefinition.Land(name).Build()));

        var check = RunData("--existing", "--check");
        check.Exit.Should().Be(1, check.Output);
        check.Output.Should().Contain("to delete").And.Contain(name);
        File.Exists(path).Should().BeTrue();

        var run = RunData("--existing");
        run.Exit.Should().Be(0, run.Output);
        File.Exists(path).Should().BeFalse();
    }

    // A card data refresh can take a card out of the pool: its file goes, and the others are still refreshed.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExistingRemovesTheFileOfACardThatLeftThePool(bool data)
    {
        const string name = "Zz Fixture Gone Card";
        const string key = "ZzFixtureGoneCard";
        Func<string[], (int Exit, string Output)> run = data ? RunData : RunCSharp;
        run(["--card", "Balduvian Bears"]);
        var declaration = CardDefinition.Creature(name, "{1}{G}", 2, 2).Build();
        var path = Path.Combine(_folder, key + (data ? DefinitionOutput.DataSuffix : ".cs"));
        File.WriteAllBytes(path, data ? DefinitionText.Write(key, declaration) : DefinitionSource.WriteBytes(new(name, key, declaration, [])));

        var check = run(["--existing", "--check"]);
        check.Exit.Should().Be(1, check.Output);
        check.Output.Should().Contain("to delete\t" + name).And.Contain("it is no card of the pool");
        File.Exists(path).Should().BeTrue("--check deletes nothing");

        run(["--existing"]).Exit.Should().Be(0);
        File.Exists(path).Should().BeFalse();
        Directory.GetFiles(_folder).Should().ContainSingle();
    }

    [Fact]
    public void ARefusedCard_IsReportedWithItsReason_AndNoFileIsWritten()
    {
        var run = Run("--card", "Diligent Farmhand");

        run.Exit.Should().Be(0, "a refusal is the report, not a failure");
        run.Output.Should().Contain("Diligent Farmhand").And.Contain("line 2 is not read whole by any family").And.Contain("1 refused");
        Directory.GetFiles(_folder).Should().BeEmpty();
    }

    [Fact]
    public void TheReportCountsACardOnce_UnderAReasonTwoOfItsLinesShare()
    {
        var run = Run("--card", "Aerid Konstrari");

        run.Output.Should().Contain("line 2 is not read whole by any family; line 3 is not read whole by any family")
            .And.Contain("  1\ta line is not read whole by any family" + Environment.NewLine);
    }

    [Fact]
    public void ACardThatIsNotInThePool_FailsTheRun()
    {
        var run = Run("--card", "No Such Card");

        run.Exit.Should().Be(1);
        run.Output.Should().Contain("No Such Card");
    }

    [Fact]
    public void AnEditedFile_FailsTheCheck_NamingTheCard_AndExistingRestoresIt()
    {
        RunCSharp("--card", "Balduvian Bears");
        var written = Read("BalduvianBears.cs");
        var path = Path.Combine(_folder, "BalduvianBears.cs");
        File.WriteAllText(path, written.Replace(", 2, 2)", ", 3, 3)", StringComparison.Ordinal));

        var check = RunCSharp("--existing", "--check");

        check.Exit.Should().Be(1);
        check.Output.Should().Contain("Balduvian Bears");
        Read("BalduvianBears.cs").Should().Contain(", 3, 3)", "--check writes nothing");

        RunCSharp("--existing").Exit.Should().Be(0);
        Read("BalduvianBears.cs").Should().Be(written);
    }

    [Fact]
    public void AFileOfACardThatNoLongerGenerates_IsDeletedByExisting()
    {
        var path = Path.Combine(_folder, "PollutedDelta.cs");
        var declaration = CardDefinition.Land("Polluted Delta").Build();
        File.WriteAllBytes(path, DefinitionSource.WriteBytes(new("Polluted Delta", "PollutedDelta", declaration, [])));

        var check = RunCSharp("--existing", "--check");
        check.Exit.Should().Be(1);
        File.Exists(path).Should().BeTrue("--check deletes nothing");

        var run = RunCSharp("--existing");

        run.Exit.Should().Be(0, run.Output);
        run.Output.Should().Contain("Polluted Delta").And.Contain("1 deleted");
        File.Exists(path).Should().BeFalse();
    }

    [Fact]
    public void TwoCardsOfOneRunThatFoldToOneClassName_TheSecondIsRefused()
    {
        var plan = GenerateDefinitionsCommand.Generate(
            [WriterTestKit.Row("Zz A.B. Guard"), WriterTestKit.Row("Zz AB Guard")]);

        plan.Written.Should().ContainSingle().Which.Card.Should().Be("Zz A.B. Guard");
        plan.Refused.Should().ContainSingle().Which.Should().Match<(string Card, string Reason)>(r =>
            r.Card == "Zz AB Guard" && r.Reason.Contains("class name", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData]
    [InlineData("--family", "combat-keyword")]
    [InlineData("--line0")]
    [InlineData("--nonsense")]
    public void ARunThatSelectsNothing_IsAUsageError(params string[] args) => Run(args).Exit.Should().Be(2);
}
