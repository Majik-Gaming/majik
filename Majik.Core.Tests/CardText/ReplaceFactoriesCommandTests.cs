using FluentAssertions;
using Majik.Console.Commands;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Definitions.Storage;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardText;

/// <summary>The <c>replace-factories</c> command (hand-written cards to generated definitions).</summary>
[Trait("NotAGuard", "tests of the command over the pool and over a temporary folder of its own")]
public sealed class ReplaceFactoriesCommandTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("majik-replace-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void TheReportNamesEveryHandWrittenCardOnce_AsAdmittedOrWithItsReasons()
    {
        var report = ReplaceFactoriesCommand.Assess(ReplaceFactoriesCommand.HandWritten(), RepositoryRoot(), claims: null);

        report.Should().NotBeEmpty();
        report.Select(r => r.Card).Should().OnlyHaveUniqueItems();
        report.Should().OnlyContain(r => r.Admitted == (r.Reasons.Count == 0));
        report.Count(r => r.Generatable).Should().BePositive();
    }

    [Fact]
    public void ALineNoFamilyClaims_RefusesTheCard_NamingLineAndCitation()
    {
        var card = Fixture("Balduvian Bears", "ZzBears");

        Assess([card], claims: []).Single().Reasons.Should().BeEmpty("a card with no rules line needs no claim");
        var flyer = Fixture("Wind Drake", "ZzDrake");
        Assess([flyer], claims: []).Single().Reasons.Should().ContainSingle()
            .Which.Should().StartWith("line 1 has no claim for ");
    }

    [Fact]
    public void AClaimWithAnotherCitation_RefusesTheCard()
    {
        var flyer = Fixture("Wind Drake", "ZzDrake");

        Assess([flyer], claims: [("Wind Drake", 1, "some other citation")]).Single().Admitted.Should().BeFalse();
    }

    [Fact]
    public void AClassUsedElsewhere_ATypeUsedElsewhere_OrACycleWithARefusedCard_IsRefused()
    {
        var named = Fixture("Balduvian Bears", "ZzNamed", "public static class ZzNamed { }\npublic sealed class ZzCost { }");
        var cycle = Fixture("Diligent Farmhand", "ZzCycle");
        var sibling = new ReplaceFactoriesCommand.HandWrittenCard("Grizzled Outrider", "ZzCycle", cycle.File);
        Source("Majik.Core/Other.cs", "class Other { object X = new ZzNamed(); ZzCost? Cost; }");

        var report = Assess([named, cycle, sibling], claims: []);

        report.Single(r => r.Card == "Balduvian Bears").Reasons.Should()
            .Contain(r => r.Contains("ZzNamed") && r.Contains("Other.cs"))
            .And.Contain(r => r.Contains("ZzCost") && r.Contains("Other.cs"));
        report.Single(r => r.Card == "Grizzled Outrider").Reasons.Should()
            .Contain(r => r.Contains("registers") && r.Contains("Diligent Farmhand"));
    }

    [Fact]
    public void AMentionInACommentIsNoUse_AndATestThatNamesTheClassKeepsIt()
    {
        var card = Fixture("Balduvian Bears", "ZzBears");
        Source("Majik.Core/Other.cs", "/// <see cref=\"ZzBears\"/>\n// ZzBears\nclass Other { }");

        Assess([card], claims: []).Single().Admitted.Should().BeTrue();

        Source("Majik.Core.Tests/SomeTests.cs", "class SomeTests { void T() => ZzBears.Create(null!); }");
        Assess([card], claims: []).Single().Reasons.Should().ContainSingle().Which.Should().Contain("SomeTests.cs");
    }

    [Fact]
    public void AnInlineFallbackName_IsRefused()
    {
        var card = Fixture(ImplementedCardNames.InlineFallbackNames[0], "ZzMountain");

        Assess([card], claims: []).Single().Reasons.Should().Contain(r => r.Contains("inline fallback"));
    }

    [Fact]
    public void Apply_WritesTheGeneratorsBytes_RemovesTheCardsFiles_AndASecondRunChangesNothing()
    {
        var card = FactoryWithData("Balduvian Bears", "BalduvianBearsFactory");

        var written = ReplaceFactoriesCommand.Apply(_root, Assess([card], claims: []));

        written.Should().ContainSingle().Which.Should().Be("Balduvian Bears");
        File.Exists(card.File).Should().BeFalse();
        Directory.GetFiles(_root, "balduvian-bears.json", SearchOption.AllDirectories).Should().BeEmpty();
        var generated = Path.Combine(_root, DefinitionOutput.DirectoryPath, GeneratedDefinitionTestFiles.FileName("BalduvianBears"));
        var fresh = DefinitionGenerator.GenerateReplacing(
            EmbeddedCardRepository.Shared.GetByName("Balduvian Bears")!, typeof(ReplaceFactoriesCommandTests)).Card!;
        File.ReadAllBytes(generated).Should().Equal(DefinitionOutput.Bytes(fresh, DefinitionOutput.ActiveForm));
        ReplaceFactoriesCommand.Apply(_root, Assess([card], claims: [])).Should().BeEmpty();
    }

    [Fact]
    public void ApplyingARealFactoryInEitherFormWritesTheSameDeclaration()
    {
        // Any factory of one card the generator can write: the cards of this route are replaced one slice after another.
        var factory = ReplaceFactoriesCommand.HandWritten().GroupBy(card => card.TypeName).Where(file => file.Count() == 1)
            .Select(file => file.Single()).First(card => EmbeddedCardRepository.Shared.GetByName(card.Card) is { } row
                && row.Name == card.Card && DefinitionGenerator.GenerateReplacing(row, card.Registration!).Card is not null);
        var name = factory.Card;
        var relative = $"Majik.Core/CardData/Factories/{factory.TypeName}.cs";
        var source = File.ReadAllText(Path.Combine(RepositoryRoot(), relative));

        using var output = new GeneratedFolder();
        var cs = ApplyInto(_root, DefinitionForm.CSharp);
        var data = ApplyInto(output.Path, DefinitionForm.Data);
        Assert.Equal(cs.Definition, data.Definition);

        GeneratedCard ApplyInto(string root, DefinitionForm form)
        {
            var file = Path.Combine(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, source);
            var assessments = ReplaceFactoriesCommand.Assess([factory with { File = file }], root, claims: null);
            ReplaceFactoriesCommand.Apply(root, assessments, form).Should().Equal(name);
            File.Exists(file).Should().BeFalse();
            var card = Assert.IsType<GeneratedCard>(Assert.Single(assessments).Generated);
            var bytes = File.ReadAllBytes(Path.Combine(root, DefinitionOutput.DirectoryPath, card.ClassName + DefinitionOutput.Suffix(form)));
            if (form == DefinitionForm.Data)
                DefinitionText.Read(bytes, card.ClassName, name).Should().Be(card.Definition);
            else
                bytes.Should().Equal(DefinitionSource.WriteBytes(card));
            return card;
        }
    }

    [Fact]
    public void Apply_ThatCannotRemoveOneFile_LeavesEveryFileOfTheCardAsItWas()
    {
        var card = FactoryWithData("Balduvian Bears", "BalduvianBearsFactory");
        var json = Path.Combine(_root, "Majik.Core", "CardData", "Cards", "balduvian-bears.json");
        var assessed = Assess([card], claims: []);
        File.SetAttributes(json, FileAttributes.ReadOnly);
        try
        {
            var act = () => ReplaceFactoriesCommand.Apply(_root, assessed);

            act.Should().Throw<IOException>();
        }
        finally { File.SetAttributes(json, FileAttributes.Normal); }

        File.Exists(card.File).Should().BeTrue();
        File.Exists(json).Should().BeTrue();
        Directory.GetFiles(_root, GeneratedDefinitionTestFiles.FileName("BalduvianBears"), SearchOption.AllDirectories).Should().BeEmpty();
    }

    [Fact]
    public void Apply_RemovesTheCardsRowFromAHandKeptList()
    {
        var card = FactoryWithData("Balduvian Bears", "BalduvianBearsFactory");
        var list = Source("Majik.Core/CardData/LandsBuiltByDefinition.cs",
            "    [\n        \"Balduvian Bears\",\n        \"Kird Ape\",\n    ];\n");

        ReplaceFactoriesCommand.Apply(_root, Assess([card], claims: []));

        File.ReadAllText(list).Should().Be("    [\n        \"Kird Ape\",\n    ];\n");
    }

    [Fact]
    public void Apply_RemovesTheCardsOwnDataFile_ThoughItsFactoryNeverReadIt()
    {
        var json = Source("Majik.Core/CardData/Cards/balduvian-bears.json", "{}");
        var golden = Source("Majik.Core.Tests/CardData/Definitions/golden/balduvian-bears.json", "{}");

        ReplaceFactoriesCommand.Apply(_root, Assess([Fixture("Balduvian Bears", "BalduvianBearsFactory")], claims: []));

        File.Exists(json).Should().BeFalse("left behind, it would give the card a second route");
        File.Exists(golden).Should().BeFalse();
    }

    [Fact]
    public void Apply_AddsTheCardsInAListOfTheirOwn_InNameOrder_AndLeavesTheSharedListAlone()
    {
        var cards = new[]
        {
            Fixture("Grizzled Outrider", "GrizzledOutriderFactory"),
            FactoryWithData("Balduvian Bears", "BalduvianBearsFactory"),
        };
        var shared = Source(ReplaceFactoriesCommand.Replaced, "Ainok Tracker\nZodiac Monkey\n");

        ReplaceFactoriesCommand.Apply(_root, Assess(cards, claims: []));

        File.ReadAllText(shared).Should().Be("Ainok Tracker\nZodiac Monkey\n");
        File.ReadAllText(Path.Combine(_root, ReplaceFactoriesCommand.ReplacedFolder, "balduvian-bears.txt"))
            .Should().Be("Balduvian Bears\nGrizzled Outrider\n");
    }

    [Fact]
    public void ACardThatWasNotCompared_OrPlaysDifferently_OrWasNotPlayedWhole_IsRefusedUnlessTheReasonIsGiven()
    {
        var cards = Assess([Fixture("Balduvian Bears", "ZzBears"), Fixture("Diligent Farmhand", "ZzFarmhand"),
            Fixture("Grizzled Outrider", "ZzOutrider"), Fixture("Wind Drake", "ZzDrake")], claims: [])
            .Select(card => card with { Reasons = [] }).ToList();
        string[] compared = ["same\tBalduvian Bears", "differs\tDiligent Farmhand\tDiligent Farmhand: dies",
            "not-played\tGrizzled Outrider\tnever activated: {T}"];

        string[] Refused(params string[] explained) =>
            [.. ReplaceFactoriesCommand.Compared(cards, compared, explained).Where(c => !c.Admitted).Select(c => c.Card)];

        Refused().Should().Equal("Diligent Farmhand", "Grizzled Outrider", "Wind Drake");
        Refused("Diligent Farmhand\tthe factory read \"you\" as the owner (CR 109.5)", "Grizzled Outrider\t", "Wind Drake\tread by eye")
            .Should().Equal(["Grizzled Outrider", "Wind Drake"], "a reason is words, and a card nobody compared has none");
    }

    [Fact]
    public void ACohortWithOneCardOfAFactoryFile_TakesTheOthersOfThatFile_SoNoneIsLost()
    {
        var bears = Fixture("Balduvian Bears", "ZzCycle");
        var outrider = new ReplaceFactoriesCommand.HandWrittenCard("Grizzled Outrider", "ZzCycle", bears.File);
        var all = Assess([bears, outrider, Fixture("Coral Eel", "ZzEel")], claims: []);

        var cohort = ReplaceFactoriesCommand.WithTheirFiles([all[0]], all).ToList();

        cohort.Select(c => c.Card).Should().Equal("Balduvian Bears", "Grizzled Outrider");
        ReplaceFactoriesCommand.Apply(_root, cohort).Should().Equal("Balduvian Bears", "Grizzled Outrider");
        Directory.GetFiles(_root, GeneratedDefinitionTestFiles.FileName("GrizzledOutrider"), SearchOption.AllDirectories).Should().ContainSingle();
    }

    [Fact]
    public void Apply_WithNoComparison_IsRefused()
    {
        using var output = new StringWriter();

        ReplaceFactoriesCommand.Run(["--apply", "--all-admitted"], output).Should().Be(2);
        output.ToString().Should().Contain("--compared");
    }

    private IReadOnlyList<ReplaceFactoriesCommand.Assessment> Assess(
        IEnumerable<ReplaceFactoriesCommand.HandWrittenCard> cards, IEnumerable<(string, int, string)> claims) =>
        ReplaceFactoriesCommand.Assess([.. cards], _root, [.. claims]);

    private string Source(string path, string text)
    {
        var full = Path.Combine(_root, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
        return full;
    }

    private ReplaceFactoriesCommand.HandWrittenCard Fixture(string card, string type, string? source = null) =>
        new(card, type, Source($"Majik.Core/CardData/Factories/{type}.cs", source ?? $"public static class {type} {{ }}"));

    private ReplaceFactoriesCommand.HandWrittenCard FactoryWithData(string card, string type)
    {
        Source("Majik.Core/CardData/Cards/balduvian-bears.json", "{}");
        Source("Majik.Core.Tests/CardData/Definitions/golden/balduvian-bears.json", "{}");
        return Fixture(card, type, $"public static class {type} {{ public const string Slug = \"balduvian-bears\"; }}");
    }

    private static string RepositoryRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
            if (File.Exists(Path.Combine(folder.FullName, "Majik.sln"))) return folder.FullName;
        throw new InvalidOperationException("Majik.sln not found above the test folder.");
    }
}
