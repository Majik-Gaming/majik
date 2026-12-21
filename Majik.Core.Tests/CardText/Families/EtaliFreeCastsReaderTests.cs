using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "Unit tests of the owned attack trigger reader and writer")]
public sealed class EtaliFreeCastsReaderTests
{
    private const string Etali = "Etali, Primal Storm";
    private const string Printed = "Whenever Etali attacks, exile the top card of each player's library, "
        + "then you may cast any number of spells from among those cards without paying their mana costs.";

    [Fact]
    public void TheCompleteOwnedParagraphRoundTripsTheShortenedName()
    {
        var card = EmbeddedCardRepository.Shared.GetByName(Etali)!;
        var family = new TriggeredLineFamily();
        var line = Assert.Single(PrintedLines.Of(card), line => line.Number == 1);
        var reading = Assert.IsType<LineReading>(family.Read(card, line));
        family.TryRender(reading).Should().Be(Printed);
        Grammar.Engine.ReadLine<LineReading>(line, card, out _).Should().Be(reading);
        var frame = new TriggeredAbilityDef(new TriggerDef.AttacksSelf("Etali"), new EffectDef.ExileTopOfEachLibraryAndCastSpells());
        TriggeredLineFamily.Frame(reading).Should().Be(frame);
        Assert.Single(NamedCardFactory.DeclaredDefinitionOf(Etali)!.Faces[0].Abilities).Should().Be(frame);
    }

    [Theory]
    [InlineData("Etali attacks", "Another Dragon attacks")]
    [InlineData("Etali attacks", "Etali attacks while you don't control another Dinosaur")]
    [InlineData("Whenever Etali attacks", "When Etali enters")]
    [InlineData("each player's library", "each opponent's library")]
    [InlineData("the top card", "the top two cards")]
    [InlineData("cast any number of spells", "play any number of cards")]
    [InlineData("cast any number of spells", "cast one spell")]
    [InlineData("without paying their mana costs", "without paying their mana costs this turn")]
    [InlineData(", then you may cast any number of spells from among those cards without paying their mana costs", "")]
    public void ChangesToTheEventCohortOrPermissionDoNotClaimThisProof(string before, string after)
    {
        var raw = Printed.Replace(before, after, StringComparison.Ordinal);
        var card = Host(raw);
        var line = Assert.Single(PrintedLines.Of(card), line => line.Number == 1);
        new TriggeredLineFamily().Read(card, line).Should().BeNull();
        Grammar.Engine.ReadLine<LineReading>(line, card, out _).Should().BeNull();
    }

    [Fact]
    public void OnlyAnOwnedOccurrenceCanAttachTheAttackAbility()
    {
        var family = new TriggeredLineFamily();
        foreach (var oracle in new[] { "Station\n8+| Flying\n" + Printed,
                     "Equipped creature has “{T}: Create a Dragon token with “Flying\n" + Printed + "””" })
        {
            var card = Host(oracle);
            family.Read(card, Printed).Should().BeNull();
            Grammar.Engine.ReadLine<LineReading>(Printed, card, out _).Should().BeNull();
            foreach (var line in PrintedLines.Of(card)) family.Read(card, line).Should().BeNull();
        }
    }

    private static CardEntity Host(string oracle) =>
        new() { Name = Etali, TypeLine = "Legendary Creature — Elder Dinosaur", OracleText = oracle };
}
