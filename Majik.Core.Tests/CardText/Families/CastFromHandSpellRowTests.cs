using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>The "cast-from-hand" row of <see cref="InstructionSpellFamily"/>: it reads one printed sentence, cites and prints
/// it back, and refuses the wordings one word away (CR 118.9, 601.3e).</summary>
[Trait("Category", "Guard")]
public sealed class CastFromHandSpellRowTests
{
    private static readonly InstructionSpellFamily Family = new();

    private static CardEntity Spell(string text) =>
        Row("Zz Fixture Spell", "Sorcery", text, cost: "{2}{W}", power: null, toughness: null);

    [Theory]
    [InlineData("You may cast a spell with mana value 0 or less from your hand without paying its mana cost.", 0)]
    [InlineData("You may cast a spell with mana value 3 or less from your hand without paying its mana cost.", 3)]
    [InlineData("You may cast a spell with mana value 12 or less from your hand without paying its mana cost.", 12)]
    public void TheSentenceIsReadCitedAndPrintedBack(string paragraph, int maximum)
    {
        var reading = Family.Read(Spell(paragraph), paragraph);

        reading.Should().NotBeNull();
        InstructionSpellFamily.PartitionOf(reading!).Should().Be("cast-from-hand");
        Family.TryRender(reading!).Should().Be(paragraph);
        Family.Uncite(Family.Cite(reading!)).Should().Be(reading);
        Family.DefineSpell(reading!)!.Effect.Should().Be(new EffectDef.CastFromHandForFree(maximum));
    }

    [Theory]
    [InlineData("You may cast a spell with mana value 3 or greater from your hand without paying its mana cost.")]
    [InlineData("You may cast a spell with mana value X or less from your hand without paying its mana cost.")]
    [InlineData("You may cast a spell with mana value 03 or less from your hand without paying its mana cost.")]
    [InlineData("You may cast a creature spell with mana value 3 or less from your hand without paying its mana cost.")]
    [InlineData("You may cast a spell with mana value 3 or less from your graveyard without paying its mana cost.")]
    [InlineData("You may cast a spell with mana value 3 or less from your hand.")]
    [InlineData("You may cast a spell from your hand without paying its mana cost.")]
    [InlineData("You may cast a spell with mana value 3 or less from your hand without paying its mana cost. Draw a card.")]
    public void AWordingOneWordAway_IsReadByNoRow(string paragraph) =>
        Family.Read(Spell(paragraph), paragraph).Should().BeNull();
}
