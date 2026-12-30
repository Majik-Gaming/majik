using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>The reader and writer of a counted bonus for an attached permanent or a group.</summary>
[Trait("NotAGuard", "unit tests of one family's reader and writer")]
public sealed class StaticCountBonusFamilyWriterTests
{
    private const string Equipment = "Artifact — Equipment";
    private const string Aura = "Enchantment — Aura";

    private static CardEntity Card(string type, string text) => Row("Fixture Thing", type, text, "{2}", null, null);

    [Theory]
    [InlineData(Equipment, "Equipped creature gets +1/+1 for each artifact you control.", "equipped +1/+1; artifact you control")]
    [InlineData(Equipment, "Equipped creature gets +1/+1 for each color among permanents you control.", "equipped +1/+1; color among permanents you control")]
    [InlineData("Enchantment", "All creatures get -X/-0, where X is the number of cards in your hand.", "of:all_creatures -X/-0; cards in your hand")]
    [InlineData(Equipment, "Equipped creature gets +1/+1 for each artifact and/or enchantment you control.", "equipped +1/+1; artifact and/or enchantment you control")]
    [InlineData(Equipment, "Equipped creature gets +X/+1, where X is the number of artifacts you control.", "equipped +X/+1; artifacts you control")]
    [InlineData(Equipment, "Equipped creature gets +1/+0 for each Gate you control and has vigilance and menace.", "equipped +1/+0 vigilance|menace; Gate you control")]
    [InlineData(Aura, "Enchanted creature gets -1/-1 for each Swamp you control.", "enchanted -1/-1; Swamp you control")]
    [InlineData(Aura, "Enchanted creature gets -X/-0, where X is the number of cards in your graveyard.", "enchanted -X/-0; cards in your graveyard")]
    [InlineData(Aura, "Enchanted creature gets +2/+2 for each other enchantment on the battlefield.", "enchanted +2/+2; other enchantment on the battlefield")]
    [InlineData(Aura, "Domain — Enchanted creature gets +1/+1 for each basic land type among lands you control.", "Domain enchanted +1/+1; basic land type among lands you control")]
    [InlineData("Enchantment", "Creatures you control get +0/+1 for each Gate you control and have vigilance.", "of:creatures_you_control +0/+1 vigilance; Gate you control")]
    public void ReadsACountedBonusAndWritesIt(string type, string line, string parameters)
    {
        var card = Card(type, line);

        new StaticCountBonusFamily().Read(card, line)!.Parameters.Should().Be(parameters);
        Written(card);
    }

    [Theory]
    // The count is of the affected creature, which no noun says.
    [InlineData(Equipment, "Equipped creature gets +1/+1 for each Equipment attached to it.")]
    [InlineData(Aura, "Enchanted creature gets +2/+2 for each Aura and Equipment attached to it.")]
    // "Other" than the enchanted or equipped creature.
    [InlineData(Aura, "Enchanted creature gets +1/+1 for each other creature you control.")]
    [InlineData(Equipment, "Equipped creature gets +1/+1 for each other creature you control.")]
    [InlineData("Enchantment", "Creatures you control get +1/+1 for each other creature you control.")]
    // Counts no reader reads, or a shape with no game.
    [InlineData(Equipment, "Equipped creature gets +1/+1 for each charge counter on this Equipment.")]
    [InlineData(Equipment, "Equipped creature gets +0/+0 for each artifact you control.")]
    [InlineData(Equipment, "Equipped creature gets +1/+1 for each artifact you control until end of turn.")]
    [InlineData(Equipment, "Equipped creature gets +1/+1 for each artifact you control and can't be blocked.")]
    [InlineData(Equipment, "Equipped creature gets +X/+X, where X is the number of artifacts you control and has trample.")]
    [InlineData(Aura, "Equipped creature gets +1/+1 for each artifact you control.")]
    [InlineData("Instant", "Creatures you control get +1/+1 for each artifact you control.")]
    public void RefusesAWordingWithNoGame(string type, string line) =>
        new StaticCountBonusFamily().Read(Card(type, line), line).Should().BeNull();
}
