using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// CR 716.2b, 721.2b — each face of an adventurer card has its own characteristics, so a family that opted in reads a
/// face's printed line against that face alone, and the reading stands for that one line of the card.
/// </summary>
[Trait("Category", "Guard")]
public sealed class InsetFaceReadingTests
{
    private static readonly string[] OptedIn =
        ["combat-keyword", "flash", "pump-until-end-of-turn", "fixed-creature-token-spell", "discard-then-draw-spell",
            "flash-permission", "additional-trigger-firings", "put-counters-spell", "group-tap-mana", "triggered",
            PrintedManaWardFamily.FamilyName, TokensTogetherSpellFamily.FamilyName];

    private static CardEntity Pool(string name) => EmbeddedCardRepository.Shared.GetByName(name)!;

    [Theory]
    [InlineData("Stormshriek Feral // Flush Out", 1, "combat-keyword")]
    [InlineData("Stormshriek Feral // Flush Out", 2, "pump-until-end-of-turn")]
    [InlineData("Stormshriek Feral // Flush Out", 3, "discard-then-draw-spell")]
    [InlineData("Whirlwing Stormbrood // Dynamic Soar", 1, "flash")]
    [InlineData("Whirlwing Stormbrood // Dynamic Soar", 2, "combat-keyword")]
    [InlineData("Horned Loch-Whale // Lagoon Breach", 2, PrintedManaWardFamily.FamilyName)]
    [InlineData("Virtue of Knowledge // Vantress Visions", 1, "additional-trigger-firings")]
    [InlineData("Brightcap Badger // Fungus Frolic", 1, "group-tap-mana")]
    [InlineData("Brightcap Badger // Fungus Frolic", 2, "triggered")]
    [InlineData("Brightcap Badger // Fungus Frolic", 3, "fixed-creature-token-spell")]
    [InlineData("Devouring Sugarmaw // Have for Dinner", 3, TokensTogetherSpellFamily.FamilyName)]
    public void AFaceLineIsReadOnItsOwnFace_AndCitesBackToThatOneLine(string name, int number, string family)
    {
        var card = Pool(name);
        var line = PrintedLines.Of(card)[number];
        var reader = FamilyRegistry.LineFamily(family);

        var reading = reader.Read(card, line);

        reading.Should().NotBeNull($"{family} reads '{line.RecordText}' on its own face");
        reader.ParametersOf(card, line.RecordText).Should().Be(reading!.Parameters);
        var citation = reader.Cite(reading);
        reader.Uncite(citation, card).Should().Be(reading);
        reader.Uncite(citation, card, line).Should().Be(reading);
        LineText.Prints(reader.TryRender(reading)!, line.RecordText, card).Should().BeTrue("the reading renders to the line");
        FamilyRegistry.LineFamilies.Where(f => f.Read(card, line) is not null).Should().ContainSingle();
    }

    [Theory]
    [InlineData("Flying")]
    [InlineData("Flash")]
    [InlineData("Ward {2}")]
    public void TheSameWordsOnTheOtherFaceAreNotClaimed(string text)
    {
        var card = Adventurer(front: "Draw a card.", inset: text);

        var inset = PrintedLines.Of(card).Single(line => line.Text == text);

        FamilyRegistry.LineFamilies.Where(f => f.Read(card, inset) is not null).Should().BeEmpty(
            "the inset is a sorcery: it has no keyword of a permanent");
    }

    [Fact]
    public void ATokenSpellOnThePermanentFaceIsNotClaimed()
    {
        const string text = "Create two 1/1 green Saproling creature tokens.";
        var card = Adventurer(front: text, inset: "Draw a card.");

        var front = PrintedLines.Of(card).Single(line => line.Text == text);

        FamilyRegistry.LineFamily("fixed-creature-token-spell").Read(card, front).Should().BeNull();
        FamilyRegistry.LineFamily("fixed-creature-token-spell").Read(card, front.RecordText).Should().BeNull();
    }

    // "triggered" claims on a face only its partition proved there, the end-step token: no other card's trigger.
    [Fact]
    public void TheTriggeredFamilyClaimsOnAFaceOnlyTheShapeProvedThere()
    {
        var family = FamilyRegistry.LineFamily("triggered");

        var read = EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue)
            .Where(card => card.Layout == "adventure")
            .SelectMany(card => PrintedLines.Of(card).Where(line => line.Number > 0 && family.Read(card, line) is not null)
                .Select(line => $"{card.Name} {line.Number}"));

        read.Should().Equal("Brightcap Badger // Fungus Frolic 2");
    }

    [Fact]
    public void AFamilyThatDidNotOptIn_ReadsOnTheAdventurerRowsOnlyWhatItAlreadyRead()
    {
        var rows = EmbeddedCardRepository.Shared.Search(null, implementedOnly: false, limit: int.MaxValue)
            .Where(card => card.Layout == "adventure").ToList();

        var others = rows.SelectMany(card => PrintedLines.Of(card).Where(line => line.Number > 0)
                .SelectMany(line => FamilyRegistry.LineFamilies.Where(f => !OptedIn.Contains(f.Name) && f.Read(card, line) is not null)
                    .Select(f => $"{card.Name} {line.Number} {f.Name}")))
            .Order(StringComparer.Ordinal).ToList();

        // These families tell the faces apart themselves, and read these lines before and after.
        others.Should().Equal(
            "Bellowing Bruiser // Beat a Path 2 combat-restriction-this-turn",
            "Bonecrusher Giant // Stomp 2 ordered-steps-spell",
            "Giant Killer // Chop Down 1 pay-and-tap-target",
            "Lovestruck Beast // Heart's Desire 1 conditional-combat-restriction",
            "Sea Hag // Aquatic Ingress 2 combat-restriction-this-turn",
            "Smaug, the Great Calamity // Spew Flame 2 targeted-damage",
            "Twinmaw Stormbrood // Charring Bite 3 targeted-damage");
    }

    [Fact]
    public void TheGeneratorWritesBothFacesOfAnAdventurerCard()
    {
        var row = Pool("Faerie Guidemother // Gift of the Fae");

        var result = DefinitionGenerator.Generate(row);

        result.Refusals.Should().BeEmpty();
        var definition = result.Card!.Definition;
        definition.Layout.Should().Be(Layout.Adventure);
        definition.Faces.Select(face => face.Printed.Name).Should().Equal("Faerie Guidemother", "Gift of the Fae");
        definition.Faces[1].Spell.Should().NotBeNull();
        DefinitionSource.Write(result.Card).Should().Contain("CardDefinition.Adventurer(CardName,")
            .And.Contain("Creature(\"Faerie Guidemother\"").And.Contain("Sorcery(\"Gift of the Fae\"")
            .And.Contain("CardSubtype.Adventure");
        using var game = new Majik.TestSupport.TestGame();
        var card = (Majik.Core.Cards.Card)DefinitionBuild.Build(definition, game.Alice);
        card.Name.Should().Be("Faerie Guidemother");
        card.AdventureSpec!.Name.Should().Be("Gift of the Fae");
    }

    [Theory]
    [InlineData("Fae of Wishes // Granted", "line 3 (Granted)")]
    [InlineData("Virtue of Knowledge // Vantress Visions", "line 2 (Vantress Visions)")]
    public void ARefusalNamesTheFaceAndTheLine(string name, string named)
    {
        var result = DefinitionGenerator.Generate(Pool(name));

        result.Card.Should().BeNull();
        result.Refusals.Should().Contain(reason => reason.Contains(named, StringComparison.Ordinal));
    }

    private static CardEntity Adventurer(string front, string inset) => new()
    {
        Name = "Front // Inset",
        Layout = "adventure",
        TypeLine = "Creature — Faerie // Sorcery — Adventure",
        ManaCost = "{W} // {1}{W}",
        Faces =
        [
            new("Front", "{W}", "Creature — Faerie", front, "1", "1"),
            new("Inset", "{1}{W}", "Sorcery — Adventure", inset),
        ],
    };
}
