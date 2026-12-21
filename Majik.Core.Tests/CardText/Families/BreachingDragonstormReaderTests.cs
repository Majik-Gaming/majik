using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of the entry trigger reader and writer")]
public sealed class BreachingDragonstormReaderTests
{
    private const string Name = "Breaching Dragonstorm";
    private const string Printed = "When this enchantment enters, exile cards from the top of your library until you exile a nonland card. "
        + "You may cast it without paying its mana cost if that spell's mana value is 8 or less. If you don't, put that card into your hand.";

    [Fact]
    public void TheCompleteOwnedParagraphRoundTripsTheBoundAndHandFallback()
    {
        var card = EmbeddedCardRepository.Shared.GetByName(Name)!;
        var family = new TriggeredLineFamily();
        var line = Assert.Single(PrintedLines.Of(card), line => line.Number == 1);
        var reading = Assert.IsType<LineReading>(family.Read(card, line));
        family.TryRender(reading).Should().Be(Printed);
        Grammar.Engine.ReadLine<LineReading>(line, card, out _).Should().Be(reading);
        var frame = new TriggeredAbilityDef(new TriggerDef.EntersSelf("this enchantment"), new EffectDef.ExileUntilNonlandCastOrHand(8));
        TriggeredLineFamily.Frame(reading).Should().Be(frame);
        NamedCardFactory.DeclaredDefinitionOf(Name)!.Faces[0].Abilities[0].Should().Be(frame);
    }

    [Theory]
    [InlineData("8 or less", "less than 8")]
    [InlineData("8 or less", "X or less")]
    [InlineData("8 or less", "08 or less")]
    [InlineData("8 or less", "2147483647 or less")]
    [InlineData("a nonland card", "a nonland card with mana value 8 or less")]
    [InlineData("without paying its mana cost", "for its mana cost")]
    [InlineData("You may cast", "Cast")]
    [InlineData("If you don't, put that card into your hand.", "Put the rest on the bottom in a random order.")]
    [InlineData(" If you don't, put that card into your hand.", "")]
    [InlineData("When this enchantment enters", "When this enchantment dies")]
    [InlineData("When this enchantment enters", "Whenever a creature you control enters")]
    [InlineData("When this enchantment enters", "When this enchantment enters, if you control a Dragon")]
    public void OtherStoppingConditionsCostsAndFallbacksAreNotClaimed(string original, string replacement)
    {
        var changed = Printed.Replace(original, replacement, StringComparison.Ordinal);
        var card = Host(changed);
        var line = Assert.Single(PrintedLines.Of(card), line => line.Number > 0);
        new TriggeredLineFamily().Read(card, line).Should().BeNull();
        Grammar.Engine.ReadLine<LineReading>(line, card, out _).Should().BeNull();
    }

    [Fact]
    public void AQuotedOrThresholdOccurrenceIsNeverAnOwnedTrigger()
    {
        var family = new TriggeredLineFamily();
        foreach (var oracle in new[] { "Station\n8+| Flying\n" + Printed,
                     "Equipped creature has “{T}: Create a Dragon token with “Flying\n" + Printed + "””" })
        {
            var card = Host(oracle);
            family.Read(card, Printed).Should().BeNull();
            Grammar.Engine.ReadLine<LineReading>(Printed, card, out _).Should().BeNull();
            foreach (var actual in PrintedLines.Of(card)) family.Read(card, actual).Should().BeNull();
        }
    }

    private static CardEntity Host(string oracle) => new() { Name = "Fixture Dragonstorm", TypeLine = "Enchantment", OracleText = oracle };
}
