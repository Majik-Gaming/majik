using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>#6076 — the writer of "When this creature dies, draw a card." and its two- and three-card wordings
/// (CR 603.6c, 603.10a, 700.4).</summary>
[Trait("NotAGuard", "unit tests of one family's writer, the command over a folder of its own")]
public sealed class DiesDrawWriterTests
{
    private static TriggeredAbilityDef Draw(int count, params TargetSpec[] targets) =>
        new(new TriggerDef.DiesSelf(), new EffectDef.Draw(new QuantityDef.Fixed(count)), Seq.Of(targets));

    [Theory]
    [InlineData(1, "a card")]
    [InlineData(2, "two cards")]
    [InlineData(3, "three cards")]
    public void ADrawOfOneToThree_IsWrittenAsTheTypedTrigger(int count, string wording)
    {
        var text = FileOf(Row("Zz Fixture Dier", text: $"When this creature dies, draw {wording}."));

        text.Should().Contain($"new TriggeredAbilityDef(new TriggerDef.DiesSelf(), new EffectDef.Draw(new QuantityDef.Fixed({count})))")
            .And.NotContain("When this creature dies");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(-1)]
    public void ADrawTheFamilyDoesNotRead_HasNoWriter(int count)
    {
        var write = () => DefinitionSource.Write(Hand(Draw(count)));

        write.Should().Throw<NotSupportedException>().Which.Message.Should().Contain("ability 0");
    }

    [Fact]
    public void ADrawWithATarget_HasNoWriter()
    {
        var write = () => DefinitionSource.Write(Hand(Draw(1, TargetSpec.CreaturePermanent)));

        write.Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void TwoDrawsOfACard_AreBothWritten_InOrder()
    {
        var text = DefinitionSource.Write(Hand(Draw(1), Draw(2)));

        text.Should().Contain("Fixed(1))))\n        .WithAbility(new TriggeredAbilityDef(new TriggerDef.DiesSelf(), new EffectDef.Draw(new QuantityDef.Fixed(2))));\n");
    }

    // #5972 — the same cards through the command, which writes the committed file.
    [Theory]
    [InlineData("Purple-Crystal Crab", "PurpleCrystalCrab.cs", "new EffectDef.Draw(new QuantityDef.Fixed(1))")]
    [InlineData("Spore Crawler", "SporeCrawler.cs", "new EffectDef.Draw(new QuantityDef.Fixed(1))")]
    [InlineData("Youthful Scholar", "YouthfulScholar.cs", "new EffectDef.Draw(new QuantityDef.Fixed(2))")]
    public void ADiesDrawCard_IsWrittenByTheCommandAsTheTypedTrigger(string card, string file, string effect)
    {
        using var folder = new GeneratedFolder();

        var run = folder.Run("--card", card);

        run.Exit.Should().Be(0, run.Output);
        run.Output.Should().Contain("1 written");
        folder.Read(file).Should().Contain("new TriggeredAbilityDef(new TriggerDef.DiesSelf(), " + effect + ")")
            .And.NotContain("When this creature dies");
    }
}
