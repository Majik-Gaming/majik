using System.Text.RegularExpressions;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.TestSupport;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of a whole-line reader and its definition output")]
public sealed class PartnerWriterTests
{
    private const string Reminder = " (You can have two commanders if both have partner.)";

    private static readonly PartnerFamily Family = new();

    private static CardEntity Bearer(string text, string type = "Legendary Creature — Elf") =>
        new() { Name = "Bearer", TypeLine = type, OracleText = text };

    // The pool's own list of the line, found without the family: a whole printed line that is "Partner" with or
    // without reminder text (CR 702.124a, 207.2).
    [Fact]
    public void ReadsEveryPrintedPartnerLineOfThePool_AndRendersItBack()
    {
        var rows = EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue);
        var printing = rows.Where(card => Regex.IsMatch(card.OracleText ?? "", @"(?m)^Partner( \([^()]*\))?$")).ToList();
        var read = rows.Where(card => PrintedLines.Of(card)
            .Any(line => line.Number > 0 && Family.Read(card, line.RecordText) is not null)).ToList();

        printing.Should().NotBeEmpty();
        printing.Should().Contain(card => card.Name == "Akroma, Vision of Ixidor", "it prints the line with no reminder text");
        printing.Should().Contain(card => card.Name == "Kodama of the East Tree", "it prints the reminder text");
        read.Select(card => card.Name).Should().BeEquivalentTo(printing.Select(card => card.Name));
        foreach (var card in read)
        {
            var reading = Family.Read(card, "Partner");
            reading.Should().Be(new LineReading("partner", "this"), card.Name);
            Family.TryRender(reading!).Should().Be("Partner");
            Family.Uncite(Family.Cite(reading!), card).Should().Be(reading);
        }
    }

    [Theory]
    [InlineData("Partner")]
    [InlineData("Partner" + Reminder)]
    public void ReadsTheWholeLine_WithOrWithoutItsReminder(string text) =>
        Family.Read(Bearer(text), text).Should().Be(new LineReading("partner", "this"));

    // CR 702.124 — the other partner abilities, and text that only mentions partners.
    [Theory]
    [InlineData("Partner with Bearer Two (When this creature enters, target player may search their library.)")]
    [InlineData("Partner with Bearer Two")]
    [InlineData("Partner—Friends forever (You can have two commanders if both have this ability.)")]
    [InlineData("Partner—Survivors")]
    [InlineData("Partner — Father & son")]
    [InlineData("Friends forever")]
    [InlineData("Doctor's companion")]
    [InlineData("Choose a Background")]
    [InlineData("Partner, trample")]
    [InlineData("Flying, partner")]
    [InlineData("partner")]
    [InlineData("Partner.")]
    [InlineData("Commanders you control have partner.")]
    [InlineData("Creatures with partner get +1/+1.")]
    public void RefusesEveryOtherWording(string text) => Family.Read(Bearer(text), text).Should().BeNull();

    [Theory]
    [InlineData("Creature — Elf")]
    [InlineData("Legendary Artifact")]
    [InlineData("Legendary Enchantment — Background")]
    [InlineData("Legendary Creature — Elf // Instant — Adventure")]
    public void RefusesACardThatIsNoOneFacedLegendaryCreatureOrPlaneswalker(string type) =>
        Family.Read(Bearer("Partner", type), "Partner").Should().BeNull();

    [Theory]
    [InlineData("that", null, null)]
    [InlineData("this", "Bearer", null)]
    [InlineData("this", null, "x")]
    public void DefinesNothingForAReadingItDoesNotWrite(string parameters, string? self, string? rest)
    {
        var reading = new LineReading("partner", parameters, self, rest);
        Family.TryRender(reading).Should().BeNull();
        Family.Define(reading).Should().BeNull();
    }

    [Fact]
    public void Rograkh_IsWrittenWithItsMarkerOnce_AndBuilds()
    {
        var generated = Written(Pool("Rograkh, Son of Rohgahh"));
        generated.Definition.Faces[0].Abilities.Should().ContainSingle(a => a == new AbilityDef.Keyword("Partner"));
        DefinitionSource.Write(generated).Should().Contain(".WithKeyword(\"Partner\");");

        using var game = new TestGame();
        var card = DefinitionBuild.Build(generated.Definition, game.Alice);
        card.Abilities.OfType<KeywordAbility>().Should().ContainSingle(a => a.Keyword == "Partner");
    }
}
