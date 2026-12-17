using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's writer")]
public sealed class EntersDrawWriterTests
{
    [Fact]
    public void EntryDraw_IsWrittenAfterBothPrintedKeywords()
    {
        var card = Written(Pool("Baleful Strix"));
        card.Definition.Faces[0].Abilities.Should().Equal(
            new AbilityDef.Keyword("Flying"), new AbilityDef.Keyword("Deathtouch"),
            new TriggeredAbilityDef(new TriggerDef.EntersSelf(), new EffectDef.Draw(new QuantityDef.Fixed(1))));
        DefinitionSource.Write(card).Should().Contain(
            ".WithKeyword(\"Flying\")\n        .WithKeyword(\"Deathtouch\")\n"
            + "        .WithAbility(new TriggeredAbilityDef(new TriggerDef.EntersSelf(), new EffectDef.Draw(new QuantityDef.Fixed(1))));");
    }

    [Theory]
    [InlineData("When this creature enters, draw two cards.")]
    [InlineData("When this creature enters, you may draw a card.")]
    [InlineData("When this creature enters, target player draws a card.")]
    [InlineData("When this creature enters, draw a card, then discard a card.")]
    [InlineData("When another creature enters, draw a card.")]
    public void OtherReadings_BelongOutsideThisFamily(string line)
    {
        var row = Row("Zz Fixture Draw", text: line);
        new EntersDrawFamily().Read(row, line).Should().BeNull();
    }

    [Fact]
    public void TheExactWriter_RejectsDifferentCountsTargetsOrAbilityWords()
    {
        var frame = new TriggeredAbilityDef(new TriggerDef.EntersSelf(), new EffectDef.Draw(new QuantityDef.Fixed(1)));
        IAbilitySourceWriter writer = new EntersDrawFamily();
        writer.TryWriteAbility(new TriggeredAbilityDef(frame.When, new EffectDef.Draw(new QuantityDef.Fixed(2))), "Fixture")
            .Should().BeNull();
        writer.TryWriteAbility(new TriggeredAbilityDef(frame.When, frame.Effect, Seq.Of(TargetSpec.CreaturePermanent)), "Fixture")
            .Should().BeNull();
        writer.TryWriteAbility(frame with { Word = "Landfall" }, "Fixture").Should().BeNull();
        writer.TryWriteAbility(new TriggeredAbilityDef(new TriggerDef.EntersSelf("this creature"), frame.Effect), "Fixture")
            .Should().BeNull();
    }
}
