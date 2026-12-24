using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>Several spell paragraphs make one spell that does them in printed order (CR 608.2c), its target slots numbered in
/// that order (CR 601.2c), and the rows of <see cref="InstructionSpellFamily"/>.</summary>
[Trait("Category", "Guard")]
public sealed class SpellParagraphCompositionTests
{
    private const string Destroy = "Destroy target creature.";
    private const string Exile = "Exile target nonland permanent.";
    private const string Return = "Return target creature card from your graveyard to your hand.";
    private const string Listed = "Destroy target artifact or enchantment.";
    private const string Draw = "Draw a card.";

    private static CardEntity Spell(string text, string cost = "{2}{B}", string type = "Instant") =>
        Row("Zz Fixture Spell", type, text, cost: cost, power: null, toughness: null);

    private static EffectDef.Instructions Composed(string text) =>
        Written(Spell(text)).Definition.Faces[0].Spell!.Effect.Should().BeOfType<EffectDef.Instructions>().Subject;

    [Theory]
    [InlineData(Destroy)]
    [InlineData(Exile)]
    [InlineData(Return)]
    [InlineData(Listed)]
    public void AParagraphThenADraw_IsOneSpellOfTwoStepsInPrintedOrder(string first)
    {
        var steps = Composed($"{first}\n{Draw}");

        steps.Steps.Should().Equal(
            Written(Spell(first)).Definition.Faces[0].Spell!.Effect, new EffectDef.Draw(new QuantityDef.Fixed(1)));
        steps.Joins.Should().Equal(EffectDef.StepJoin.Paragraph);
        Written(Spell($"{first}\n{Draw}")).Definition.Faces[0].Spell!.Targets.Should()
            .Equal(Written(Spell(first)).Definition.Faces[0].Spell!.Targets);
    }

    [Fact]
    public void TargetSlots_ContinueAcrossParagraphs()
    {
        var spell = Written(Spell($"{Exile}\n{Draw}\n{Return}\n{Listed}")).Definition.Faces[0].Spell!;

        spell.Targets.Should().Equal(new[] { Exile, Return, Listed }
            .Select(line => Written(Spell(line)).Definition.Faces[0].Spell!.Targets[0]));
        var steps = ((EffectDef.Instructions)spell.Effect).Steps;
        steps.Should().HaveCount(4);
        ((EffectDef.Exile)steps[0]).Who.Should().Be(new Affected.Target(0));
        ((EffectDef.ReturnFromGraveyard)steps[2]).Who.Should().Be(new Affected.Target(1));
        ((EffectDef.Destroy)steps[3]).Who.Should().Be(new Affected.Target(2));
    }

    [Theory]
    [InlineData("Destroy that creature.")]
    [InlineData("Destroy target creature instead.")]
    [InlineData("Exile another target creature.")]
    [InlineData("Zz Fixture Spell deals 2 damage to another target creature.")]
    [InlineData("If this spell was kicked, draw a card.")]
    public void AParagraphThatLeansOnAnother_LeavesTheCardRefused(string second) =>
        Refused(Spell($"{Destroy}\n{second}")).Should().NotBeEmpty();

    [Fact]
    public void AnInstructionInNoRow_LeavesTheCardRefusedForThatLineAlone() =>
        Refused(Spell($"{Destroy}\nZz an unread sentence.")).Should().ContainSingle()
            .Which.Should().Contain("line 2").And.Contain("not read whole");

    [Fact]
    public void ADrawOfX_IsARowOfTheInstructionFamily()
    {
        var card = Written(Spell("Draw X cards.", cost: "{X}{U}{U}", type: "Sorcery"));

        card.Lines.Single().Citation.Should().Be("family:spell-instruction(draw;draw X cards)");
        card.Definition.Faces[0].Spell!.Effect.Should().Be(new EffectDef.Draw(QuantityDef.AnnouncedX));
        var family = new InstructionSpellFamily();
        family.Uncite(card.Lines[0].Citation).Should().Be(card.Lines[0].Reading);
        family.TryRender(card.Lines[0].Reading).Should().Be("Draw X cards.");
    }

    [Fact]
    public void ADrawOfXThenADiscard_IsTheDrawDiscardRow()
    {
        var card = Written(Spell("Draw X cards, then discard a card.", cost: "{X}{U}{U}"));

        card.Lines.Single().Citation.Should().Be("family:spell-instruction(draw-discard;draw X cards%2C then discard a card)");
        card.Definition.Faces[0].Spell!.Effect.Should().Be(new EffectDef.Sequence(Seq.Of<EffectDef>(
            new EffectDef.Draw(QuantityDef.AnnouncedX), new EffectDef.Discard(1))));
    }

    [Theory]
    [InlineData("Draw X cards.", "{2}{U}")]
    [InlineData("Draw two cards.", "{X}{U}")]
    [InlineData("Draw X cards, then discard a card.", "{2}{U}")]
    [InlineData("Draw X cards, then discard X cards.", "{X}{U}")]
    [InlineData("Draw X plus one cards.", "{X}{U}")]
    public void WhatNoRowIs_IsNotTheInstructionFamilys(string line, string cost) =>
        new InstructionSpellFamily().Read(Spell(line, cost), line).Should().BeNull();

    [Fact]
    public void EachRow_IsFoundByReflection_AndHasItsOwnId() =>
        SpellInstructionRow.All.Select(row => row.Id).Should().OnlyHaveUniqueItems().And.Contain("draw");
}
