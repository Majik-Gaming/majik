using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>The wordings of "discard two cards unless you discard a [kind] card" (CR 608.2d, 701.9a), and their near
/// misses, which stay unread.</summary>
public sealed class DiscardUnlessReadingTests
{
    private static readonly WholeLineFamilyRead Family = new();

    [Theory]
    [InlineData("Draw three cards. Then discard two cards unless you discard an artifact card.")]
    [InlineData("Draw four cards. Then discard two cards unless you discard an instant or sorcery card.")]
    [InlineData("Draw three cards. Then discard two cards unless you discard a basic land card.")]
    [InlineData("Draw three cards. Then discard two cards unless you discard a creature card.")]
    [InlineData("Draw three cards. Then discard two cards unless you discard an enchantment card.")]
    [InlineData("Target player draws three cards. Then that player discards two cards unless they discard a land card.")]
    [InlineData("Target player discards two cards unless they discard an artifact card.")]
    public void TheWordsAreRead_AndPrintedBack(string paragraph)
    {
        var (family, card) = Family.Of(paragraph);
        var reading = family.Read(card, paragraph);

        reading.Should().NotBeNull();
        family.TryRender(reading!).Should().Be(paragraph);
        family.DefineSpell(reading!).Should().NotBeNull();
    }

    // Test 49: what no card here prints, and what is another shape of the game.
    [Theory]
    [InlineData("Draw three cards. Then discard two cards unless you discard two cards.")]
    [InlineData("Draw three cards. Then discard two cards unless you discard an artifact card at random.")]
    [InlineData("Draw three cards. Then discard any number of cards unless you discard an artifact card.")]
    [InlineData("Draw three cards. Then discard two cards unless you discard a legendary card.")]
    [InlineData("Draw three cards. Then discard a card unless you discard an artifact card.")]
    [InlineData("Draw three cards. Then discard two cards unless they discard an artifact card.")]
    [InlineData("Target player draws three cards. Then that player discards two cards unless you discard a land card.")]
    [InlineData("Target player discards two cards unless they discard a land card at random.")]
    [InlineData("Sacrifice it unless you discard a land card.")]
    public void OtherWordsAreNotRead(string paragraph)
    {
        var (family, card) = Family.Of(paragraph);

        family.Read(card, paragraph).Should().BeNull();
    }

    [Fact]
    public void APlainRandomDiscardUsesTheSharedDiscardRow()
    {
        const string paragraph = "Target player discards two cards at random.";
        var (family, card) = Family.Of(paragraph);
        var reading = family.Read(card, paragraph);
        reading.Should().NotBeNull();
        InstructionSpellFamily.PartitionOf(reading!).Should().Be("players-discard");
        family.TryRender(reading!).Should().Be(paragraph);
    }

    private sealed class WholeLineFamilyRead
    {
        public (InstructionSpellFamily Family, CardEntity Card) Of(string paragraph) => (new InstructionSpellFamily(), new CardEntity
        {
            Name = "Zz Fixture Spell", TypeLine = "Instant", Layout = "normal", ManaCost = "{B}", OracleText = paragraph,
        });
    }
}
