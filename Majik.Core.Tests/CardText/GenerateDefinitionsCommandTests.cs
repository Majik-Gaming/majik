using FluentAssertions;
using Majik.Console.Commands;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Xunit;

namespace Majik.Core.Tests.CardText;

/// <summary>#5893 — the <c>generate-definitions</c> command, run over a folder of its own.</summary>
[Trait("NotAGuard", "tests of the command over a temporary folder of its own")]
public sealed class GenerateDefinitionsCommandTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("majik-generated-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private (int Exit, string Output) Run(params string[] args)
    {
        using var output = new StringWriter();
        var exit = GenerateDefinitionsCommand.Run([.. args, "--out", _folder], output);
        return (exit, output.ToString());
    }

    private string Read(string file) => File.ReadAllText(Path.Combine(_folder, file));

    [Theory]
    [InlineData("Breathstealer", "{B}")]
    [InlineData("Flowstone Crusher", "{R}")]
    public void AFixedSelfTrade_GeneratesOneTypedActivation(string name, string cost)
    {
        var run = Run("--card", name);
        run.Exit.Should().Be(0, run.Output);
        run.Output.Should().Contain("1 written");
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var plan = GenerateDefinitionsCommand.Generate([card]);
        var definition = plan.Written.Should().ContainSingle().Subject.Definition;
        var frame = definition.Faces[0].Abilities.Should().ContainSingle().Subject.Should().BeOfType<ActivatedAbilityDef>().Subject;
        frame.Should().Be(new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana(cost)), default,
            new EffectDef.ModifyPt(new Affected.ThisObject("This creature"), new QuantityDef.Fixed(1),
                new QuantityDef.Fixed(-1), DurationDef.UntilEndOfTurn), TimingDef.AnyTime));
        Read(Directory.GetFiles(_folder).Select(Path.GetFileName).Single()!).Should()
            .Contain("new EffectDef.ModifyPt(Affected.ThisObject.ThisCreature,").And.NotContain("\"This creature\"");
    }

    [Fact]
    public void ANamedCard_IsWritten_AndASecondRunChangesNothing()
    {
        var first = Run("--card", "Balduvian Bears");
        first.Exit.Should().Be(0, first.Output);
        first.Output.Should().Contain("Balduvian Bears").And.Contain("1 written");
        var text = Read("BalduvianBears.cs");

        var again = Run("--card", "Balduvian Bears");

        again.Exit.Should().Be(0, again.Output);
        again.Output.Should().Contain("0 written").And.Contain("1 unchanged");
        Read("BalduvianBears.cs").Should().Be(text);
        Run("--existing", "--check").Exit.Should().Be(0);
    }

    // #5972 — "When this creature dies, draw a card." and its two-card wording are one family (CR 603.6c, 700.4).
    [Theory]
    [InlineData("Purple-Crystal Crab", "PurpleCrystalCrab.cs", "new EffectDef.Draw(new QuantityDef.Fixed(1))")]
    [InlineData("Spore Crawler", "SporeCrawler.cs", "new EffectDef.Draw(new QuantityDef.Fixed(1))")]
    [InlineData("Youthful Scholar", "YouthfulScholar.cs", "new EffectDef.Draw(new QuantityDef.Fixed(2))")]
    public void ADiesDrawCard_IsWrittenAsTheTypedTrigger(string card, string file, string effect)
    {
        var run = Run("--card", card);

        run.Exit.Should().Be(0, run.Output);
        run.Output.Should().Contain("1 written");
        Read(file).Should().Contain("new TriggeredAbilityDef(new TriggerDef.DiesSelf(), " + effect + ")")
            .And.NotContain("When this creature dies");
    }

    [Theory]
    [InlineData("Devoted Retainer", "DevotedRetainer.cs", 1)]
    [InlineData("Jade Avenger", "JadeAvenger.cs", 2)]
    public void ABushidoCard_WritesItsNumberAndTheSameBytesOnASecondRun(string card, string file, int value)
    {
        var first = Run("--card", card);
        first.Exit.Should().Be(0, first.Output);
        first.Output.Should().Contain("1 written");
        var path = Path.Combine(_folder, file);
        var bytes = File.ReadAllBytes(path);
        Read(file).Should().Contain($".WithKeyword(\"Bushido\", {value})").And.NotContain($"Bushido {value}");

        var again = Run("--card", card);
        again.Exit.Should().Be(0, again.Output);
        again.Output.Should().Contain("1 unchanged");
        File.ReadAllBytes(path).Should().Equal(bytes);
    }

    [Theory]
    [InlineData("Kami of Empty Graves", "KamiOfEmptyGraves.cs", 3, 1)]
    [InlineData("Forked-Branch Garami", "ForkedBranchGarami.cs", 4, 2)]
    public void ASoulshiftLine_WritesOneAbilityPerOccurrence(string name, string file, int value, int count)
    {
        var first = Run("--card", name);
        first.Exit.Should().Be(0, first.Output);
        first.Output.Should().Contain("1 written");
        var definition = GenerateDefinitionsCommand.Generate([EmbeddedCardRepository.Shared.GetByName(name)!])
            .Written.Should().ContainSingle().Subject.Definition;
        definition.Faces[0].Abilities.Should().Equal(
            Enumerable.Repeat<AbilityDef>(new AbilityDef.Keyword("Soulshift") { Value = value }, count));

        var path = Path.Combine(_folder, file);
        var bytes = File.ReadAllBytes(path);
        Read(file).Split($".WithKeyword(\"Soulshift\", {value})").Should().HaveCount(count + 1);
        Read(file).Should().NotContain($"Soulshift {value}");
        Run("--card", name).Output.Should().Contain("1 unchanged");
        File.ReadAllBytes(path).Should().Equal(bytes);
    }

    [Fact]
    public void ASoulshiftCardWithAnUnreadSiblingLine_RemainsRefused()
    {
        var run = Run("--card", "Scuttling Death");

        run.Output.Should().Contain("1 refused").And.Contain("line 1 is not read whole by any family")
            .And.NotContain("line 2 is not read whole");
        Directory.GetFiles(_folder).Should().BeEmpty();
    }

    [Fact]
    public void ARefusedCard_IsReportedWithItsReason_AndNoFileIsWritten()
    {
        var run = Run("--card", "Kree Sentinel");

        run.Exit.Should().Be(0, "a refusal is the report, not a failure");
        run.Output.Should().Contain("Kree Sentinel").And.Contain("zone-keyword").And.Contain("1 refused");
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
        Run("--card", "Balduvian Bears");
        var written = Read("BalduvianBears.cs");
        var path = Path.Combine(_folder, "BalduvianBears.cs");
        File.WriteAllText(path, written.Replace(", 2, 2)", ", 3, 3)", StringComparison.Ordinal));

        var check = Run("--existing", "--check");

        check.Exit.Should().Be(1);
        check.Output.Should().Contain("Balduvian Bears");
        Read("BalduvianBears.cs").Should().Contain(", 3, 3)", "--check writes nothing");

        Run("--existing").Exit.Should().Be(0);
        Read("BalduvianBears.cs").Should().Be(written);
    }

    [Fact]
    public void AFileOfACardThatNoLongerGenerates_IsDeletedByExisting()
    {
        var path = Path.Combine(_folder, "KreeSentinel.cs");
        File.WriteAllText(path, "public const string CardName = \"Kree Sentinel\";\n");

        var check = Run("--existing", "--check");
        check.Exit.Should().Be(1);
        File.Exists(path).Should().BeTrue("--check deletes nothing");

        var run = Run("--existing");

        run.Exit.Should().Be(0, run.Output);
        run.Output.Should().Contain("Kree Sentinel").And.Contain("1 deleted");
        File.Exists(path).Should().BeFalse();
    }

    [Fact]
    public void TwoCardsOfOneRunThatFoldToOneClassName_TheSecondIsRefused()
    {
        var plan = GenerateDefinitionsCommand.Generate(
            [DefinitionGeneratorTests.Row("Zz A.B. Guard"), DefinitionGeneratorTests.Row("Zz AB Guard")]);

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
