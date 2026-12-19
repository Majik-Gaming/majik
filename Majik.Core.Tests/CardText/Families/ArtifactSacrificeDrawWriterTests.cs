using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>#5996, #6076 — the writer of "{mana}, {T}, Sacrifice this artifact: Draw N cards." (CR 602.2b, 601.2h,
/// 121.1).</summary>
[Trait("NotAGuard", "unit tests of one family's writer, the command over a folder of its own")]
public sealed class ArtifactSacrificeDrawWriterTests
{
    private static CardEntity Rock(string text) => Row("Zz Fixture Rock", "Artifact", text, cost: "{2}", power: null, toughness: null);

    private static ActivatedAbilityDef Frame(CostDef sacrifice, int count) =>
        new(Seq.Of<CostDef>(new CostDef.Mana("{1}{U}"), new CostDef.TapSelf(), sacrifice), default,
            new EffectDef.Draw(new QuantityDef.Fixed(count)), TimingDef.AnyTime);

    [Theory]
    [InlineData("{1}{U}, {T}, Sacrifice this artifact: Draw a card.", "{1}{U}", 1)]
    [InlineData("{1}{U}, {T}, Sacrifice this artifact: Draw two cards.", "{1}{U}", 2)]
    [InlineData("{W/U}{W/U}, {T}, Sacrifice this artifact: Draw five cards.", "{W/U}{W/U}", 5)]
    public void TheLine_IsWrittenAsTheFrame_AndTheFileHoldsNoRulesText(string line, string mana, int count)
    {
        var card = Written(Rock(line));

        card.Definition.Faces[0].Abilities.Should().ContainSingle().Which.Should().Be(
            ArtifactSacrificeDraw.Definition(new CostDef.Mana(mana), new CostDef.TapSelf(), CostDef.SacrificeSelf.ThisArtifact, count));
        DefinitionSource.Write(card).Should().Contain(
                $"ArtifactSacrificeDraw.Definition(new CostDef.Mana(\"{mana}\"), new CostDef.TapSelf(), CostDef.SacrificeSelf.ThisArtifact, {count})")
            .And.NotContain("Sacrifice this artifact: Draw");
    }

    [Fact]
    public void ALineWithOnlySacrifice_WritesOnlyThatCost()
    {
        var card = Written(Rock("Sacrifice this artifact: Draw a card."));

        card.Definition.Faces[0].Abilities.Should().ContainSingle().Which.Should().Be(
            new ActivatedAbilityDef(Seq.Of<CostDef>(CostDef.SacrificeSelf.ThisArtifact), default,
                new EffectDef.Draw(QuantityDef.Of(1)), TimingDef.AnyTime));
        DefinitionSource.Write(card).Should().Contain("CostDef.SacrificeSelf.ThisArtifact")
            .And.NotContain("CostDef.Mana")
            .And.NotContain("CostDef.TapSelf");
    }

    [Theory]
    [InlineData("Sacrifice an artifact: Draw a card.")]
    [InlineData("Sacrifice this artifact: Draw two cards.")]
    [InlineData("Sacrifice this artifact: Draw a card. Activate only as a sorcery.")]
    [InlineData("{T}, Sacrifice this artifact: Draw a card.")]
    public void ALineWithDifferentCostsOrEffects_IsNotReadAsSacrificeOnly(string line) =>
        new ArtifactSacrificeDrawFamily().Read(Rock(line), line).Should().BeNull();

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    [InlineData(-1)]
    public void ADrawTheFamilyDoesNotRead_HasNoWriter(int count)
    {
        var write = () => DefinitionSource.Write(Hand(Frame(CostDef.SacrificeSelf.ThisArtifact, count)));

        write.Should().Throw<NotSupportedException>().Which.Message.Should().Contain("ability 0");
    }

    [Fact]
    public void AnotherSpellingOfTheSource_HasNoWriter()
    {
        var write = () => DefinitionSource.Write(Hand(Frame(new CostDef.SacrificeSelf(), 2)));

        write.Should().Throw<NotSupportedException>();
    }

    [Fact]
    public void ACommandRun_WritesCouriersCapsuleAsTheFrame()
    {
        using var folder = new GeneratedFolder();

        var run = folder.Run("--card", "Courier's Capsule");

        run.Exit.Should().Be(0, run.Output);
        run.Output.Should().Contain("1 written");
        folder.Read("CouriersCapsule.cs").Should().Contain(
                "ArtifactSacrificeDraw.Definition(new CostDef.Mana(\"{1}{U}\"), new CostDef.TapSelf(), CostDef.SacrificeSelf.ThisArtifact, 2)")
            .And.NotContain("Sacrifice this artifact: Draw");
    }

    // A card with a second line no family reads is refused whole, never written without it.
    [Fact]
    public void ACardWithAnotherLineNoFormWritesYet_IsRefused() =>
        Refused(Rock("{1}{U}, {T}, Sacrifice this artifact: Draw two cards.\nThis artifact hums quietly."))
            .Should().ContainSingle().Which.Should().Be("line 2 is not read whole by any family");
}
