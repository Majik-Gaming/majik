using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

/// <summary>The readers and writers of a creature's counted size and counted bonus.</summary>
[Trait("NotAGuard", "unit tests of two families' readers and writers")]
public sealed class CountedAmountFamilyWriterTests
{
    private static CardEntity Card(string text, string? power = "*", string? toughness = "*") =>
        Row("Fixture Beast", "Creature — Beast", text, "{2}{G}", power, toughness);

    [Theory]
    [InlineData("Fixture Beast's power and toughness are each equal to the number of creatures you control.", "*", "each the number of creatures you control")]
    [InlineData("This creature's power and toughness are each equal to the number of Elves on the battlefield.", "*", "each the number of Elves on the battlefield")]
    [InlineData("Fixture Beast's power and toughness are each equal to your life total.", "*", "each your life total")]
    [InlineData("Domain — Fixture Beast's power and toughness are each equal to the number of basic land types among lands you control.", "*", "each Domain the number of basic land types among lands you control")]
    [InlineData("Fixture Beast's power and toughness are each equal to the number of artifacts, creatures, and lands you control.", "*", "each the number of artifacts, creatures, and lands you control")]
    [InlineData("Fixture Beast's power is equal to the number of cards in your hand.", "3", "power the number of cards in your hand")]
    [InlineData("Fixture Beast's power is equal to the number of instant and sorcery cards in your graveyard.", "3", "power the number of instant and sorcery cards in your graveyard")]
    [InlineData("Fixture Beast's power is equal to the number of card types among cards in all graveyards.", "3", "power the number of card types among cards in all graveyards")]
    [InlineData("Fixture Beast's power and toughness are each equal to twice the number of creatures you control.", "*", "each twice the number of creatures you control")]
    [InlineData("Fixture Beast's power and toughness are each equal to the number of creatures you control with flying.", "*", "each the number of creatures you control with flying")]
    [InlineData("Fixture Beast's power and toughness are each equal to the number of creatures your opponents control.", "*", "each the number of creatures your opponents control")]
    [InlineData("Fixture Beast's power and toughness are each equal to the number of cards in your opponents' graveyards.", "*", "each the number of cards in your opponents' graveyards")]
    [InlineData("Fixture Beast's power is equal to the greatest mana value among cards in your graveyard.", "3", "power the greatest mana value among cards in your graveyard")]
    [InlineData("Fixture Beast's power and toughness are each equal to the total mana value of other creatures you control.", "*", "each the total mana value of other creatures you control")]
    public void ReadsADefinedSizeAndWritesIt(string line, string toughness, string parameters)
    {
        var card = Card(line, toughness: toughness);

        new CountedSizeFamily().Read(card, line)!.Parameters.Should().Be(parameters);
        Written(card);
    }

    [Theory]
    [InlineData("Fixture Beast's power and toughness are each equal to the number of creatures you control plus 1.", "*")]
    [InlineData("Fixture Beast's power and toughness are each equal to the number of creatures with power 2 or greater you control.", "*")]
    [InlineData("Fixture Beast's power and toughness are each equal to the number of Crabs, Oozes, and/or Horrors you control.", "*")]
    [InlineData("Fixture Beast's power and toughness are each equal to the number of creatures you control. It can't block.", "*")]
    [InlineData("Fixture Beast's power and toughness are each equal to the number of Forests you control.", "*")] // ForestCountCharacteristicFamily
    [InlineData("Fixture Beast's power and toughness are each equal to the number of creatures you control.", "3")] // one star
    [InlineData("Fixture Beast's power is equal to the number of creatures you control.", "1+*")]
    [InlineData("Fixture Beast's power and toughness are each equal to the number of 1/1 creatures you control.", "*")]
    [InlineData("Fixture Beast's power and toughness are each equal to the number of Goblins, Elves, and Soldiers you control.", "*")]
    public void RefusesAnotherSize(string line, string toughness) =>
        new CountedSizeFamily().Read(Card(line, toughness: toughness), line).Should().BeNull();

    [Theory]
    [InlineData("This creature gets +1/+1 for each artifact you control.", "+1/+1 artifact you control")]
    [InlineData("This creature gets +2/+0 for each Equipment attached to it.", "+2/+0 Equipment attached to it")]
    [InlineData("This creature gets +2/+2 for each Aura and Equipment attached to it.", "+2/+2 Aura and Equipment attached to it")]
    [InlineData("This creature gets +1/+1 for each creature card in your graveyard.", "+1/+1 creature card in your graveyard")]
    [InlineData("This creature gets -1/-1 for each other creature on the battlefield.", "-1/-1 other creature on the battlefield")]
    [InlineData("This creature gets +1/+1 for each creature you control with flying.", "+1/+1 creature you control with flying")]
    [InlineData("This creature gets +1/+1 for each creature your opponents control.", "+1/+1 creature your opponents control")]
    [InlineData("This creature gets +1/+1 for each other creature named Fixture Beast you control.", "+1/+1 other creature named Fixture Beast you control")]
    [InlineData("This creature gets +1/+1 for each color among permanents you control.", "+1/+1 color among permanents you control")]
    [InlineData("This creature gets -X/-X, where X is your life total.", "-X/-X your life total")]
    [InlineData("This creature gets +X/+1, where X is the greatest mana value among other artifacts you control.", "+X/+1 the greatest mana value among other artifacts you control")]
    [InlineData("Domain — This creature gets +1/+1 for each basic land type among lands you control.", "Domain +1/+1 basic land type among lands you control")]
    public void ReadsABonusAndWritesIt(string line, string parameters)
    {
        var card = Card(line, "1", "3");

        new SelfCountBonusFamily().Read(card, line)!.Parameters.Should().Be(parameters);
        Written(card);
    }

    [Theory]
    [InlineData("This creature gets +1/+1 for each artifact you control until end of turn.")]
    [InlineData("This creature gets +1/+1 for each other creature named Fixture Beast you control this turn.")]
    [InlineData("This creature gets +1/+1 for each creature you control and each creature card in your graveyard.")]
    [InlineData("This creature gets +0/+0 for each artifact you control.")]
    [InlineData("Creatures you control get +1/+1 for each artifact you control.")]
    [InlineData("This Vehicle gets +1/+1 for each Goblin you control.")]
    public void RefusesAnotherBonus(string line) =>
        new SelfCountBonusFamily().Read(Card(line, "1", "3"), line).Should().BeNull();

    [Fact]
    public void AControlledCreatureTypeHasOneWriter()
    {
        var line = "This creature gets +1/+1 for each Goblin you control.";

        Written(Card(line, "1", "1"));
    }

    [Fact]
    public void ASumIsWrittenOnlyAsTheTreeItsSourceBuilds()
    {
        var writer = new DefinitionSourceWriter("Fixture Beast");
        var (a, b) = (Quantity.YourLife, Quantity.Count(Selector.Permanents(ObjectFilter.YouControl)));

        Assert.NotNull(QuantitySource.Write((a + b) + Quantity.Of(1), writer));
        Assert.Null(QuantitySource.Write(a + (b + Quantity.Of(1)), writer));
        Assert.Null(QuantitySource.Write((a + b) * 2, writer));
    }
}
