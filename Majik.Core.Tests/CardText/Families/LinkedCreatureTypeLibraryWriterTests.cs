using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

public sealed class LinkedCreatureTypeLibraryWriterTests
{
    private static readonly LinkedCreatureTypeLibraryFamily Family = new();
    private static readonly IAbilitySourceWriter Writer = Family;
    private const string Choose = LinkedCreatureTypeLibraryFamily.ChooseType;
    private const string Discount = LinkedCreatureTypeLibraryFamily.ReduceCost;
    private const string Look = LinkedCreatureTypeLibraryFamily.Look;
    private const string Text = Choose + "\n" + Discount + "\n" + Look;

    [Fact]
    public void ThreeOrdinaryLinkedLinesRoundTripAndDeclareTheSameTypedSlot()
    {
        var card = Row(Text);
        var frames = new[] { Choose, Discount, Look }.Select(line =>
        {
            var reading = Family.Read(card, line).Should().BeOfType<LineReading>().Which;
            Family.TryRender(reading).Should().Be(line);
            Family.Uncite(Family.Cite(reading), card).Should().Be(reading);
            var frame = Family.Define(reading)!.Value.Should().ContainSingle().Which;
            Writer.TryWriteAbility(frame, card.Name).Should().NotBeNull();
            return frame;
        }).ToArray();

        frames[0].Should().BeOfType<AsEntersChoiceDef>().Which.Slot.Should().Be(ChoiceSlot.CreatureType);
        frames[1].Should().BeOfType<CostModifierDef>().Which.Reads.Should().Equal(new LinkDef.Chosen(ChoiceSlot.CreatureType));
        frames[2].Should().BeOfType<TriggeredAbilityDef>().Which.Reads.Should().Equal(new LinkDef.Chosen(ChoiceSlot.CreatureType));
    }

    [Theory]
    [InlineData("choose a creature type.", "choose artifact or creature.")]
    [InlineData("Creature spells", "Spells")]
    [InlineData("{1} less", "{2} less")]
    [InlineData("look at the top", "reveal the top")]
    [InlineData("put it into your hand", "put it onto the battlefield")]
    [InlineData("If it's a creature card", "If it's a card")]
    public void DifferentChoicePaymentFilterAndVisibilityInstructionsStayUnclaimed(string term, string changed)
    {
        var card = Row(Text.Replace(term, changed, StringComparison.Ordinal));
        foreach (var printed in PrintedLines.Of(card))
            Family.Read(card, printed).Should().BeNull();
    }

    [Fact]
    public void AnUnconditionalOccurrenceKeepsItsLinkWhenATextOnlyReadingIsAmbiguous()
    {
        var card = Row(Text + "\nEquipped creature has “Flying\n" + Look + "\nTrample.”");
        Family.Read(card, Look).Should().BeNull();
        var ordinary = PrintedLines.Of(card).Single(line => line.Text == Look && LineText.IsUnconditional(line));
        Family.Read(card, ordinary).Should().NotBeNull();
        Family.Read(Row(Choose + "\n" + Discount + "\nStation\n10+ | " + Look), Look).Should().BeNull();

        var twoChoices = Row(Choose + "\n" + Text);
        Family.Read(twoChoices, Discount).Should().BeNull();
        Family.Read(twoChoices, Look).Should().BeNull();
    }

    private static CardEntity Row(string oracle) => new() { Name = "Fixture", TypeLine = "Artifact", OracleText = oracle };
}
