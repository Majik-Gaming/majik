using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's reader and writer")]
public sealed class LandSearchSpellFamilyWriterTests
{
    private static readonly LandSearchSpellFamily Family = new();

    [Theory]
    [InlineData("Farseek", "tapped;Plains|Island|Swamp|Mountain;it")]
    [InlineData("Nature's Lore", "battlefield;Forest;that card")]
    [InlineData("Three Visits", "battlefield;Forest;it")]
    [InlineData("Lay of the Land", "hand;basic land;it")]
    [InlineData("Sylvan Scrying", "hand;land;it")]
    [InlineData("Safewright Quest", "hand;Forest|Plains;it")]
    [InlineData("Beneath the Sands", "tapped;basic land;it")]
    [InlineData("Enlightened Tutor", "top;artifact or enchantment;it;that card")]
    [InlineData("Personal Tutor", "top;sorcery;it;that card")]
    [InlineData("Loyal Tutor", "top;planeswalker;it;that card")]
    [InlineData("Sylvan Tutor", "top;creature;it;that card")]
    [InlineData("Mystical Tutor", "top;instant or sorcery;it;that card")]
    [InlineData("Worldly Tutor", "top;creature;it;the card")]
    [InlineData("Cultivate", "split;basic land;those cards;up to 2")]
    [InlineData("Kodama's Reach", "split;basic land;those cards;up to 2")]
    public void TheGeneratorWritesTheExactSpell(string name, string parameters)
    {
        var row = Pool(name);
        var line = PrintedLines.Of(row).Single(l => Family.Read(row, l.RecordText) is not null);
        var reading = Family.Read(row, line.RecordText)!;
        reading.Parameters.Should().Be(parameters);
        Family.TryRender(reading).Should().Be(line.RecordText);
        Family.Uncite(Family.Cite(reading), row).Should().Be(reading);

        Written(row).Definition.Faces[0].Spell.Should().Be(Family.DefineSpell(reading));
    }

    // No pool card of the families prints a number without "up to", so the line is a fixture's.
    [Fact]
    public void APlainNumberIsRead_AndPrintedBackAsPrinted()
    {
        const string line = "Search your library for two basic land cards, put them onto the battlefield tapped, then shuffle.";
        var row = Row("Zz Fixture", typeLine: "Sorcery", text: line);
        var reading = Family.Read(row, line)!;

        reading.Parameters.Should().Be("tapped;basic land;them;2");
        Family.TryRender(reading).Should().Be(line);
        Family.Uncite(Family.Cite(reading), row).Should().Be(reading);
    }

    // Lines one word away from a read one: each is left for the step that builds it, or for no one.
    [Theory]
    [InlineData("Search your library for a creature card, put it onto the battlefield, then shuffle.")]
    [InlineData("Search your library for a land card and a creature card, reveal them, put them into your hand, then shuffle.")]
    [InlineData("Search your library for a basic land card, put it onto the battlefield, then shuffle. Draw a card.")]
    [InlineData("Search your library for a basic land card, put it onto the battlefield tapped, then shuffle. Then if you control four or more lands, untap that land.")]
    [InlineData("Search your library for up to two basic land cards with different names, put them onto the battlefield tapped, then shuffle.")]
    [InlineData("Search your library for up to two basic land cards, reveal them, put one onto the battlefield tapped and the other into your hand, then shuffle. Draw a card.")]
    [InlineData("Search your library for a basic land card, put it into your hand, then shuffle.")]
    [InlineData("Search your library for a basic land card, put it into your graveyard, then shuffle.")]
    [InlineData("Search your library for a basic land card, put it onto the battlefield tapped.")]
    [InlineData("Search your library and graveyard for a Forest card, put it onto the battlefield, then shuffle.")]
    [InlineData("Search your library for a basic Wastes card, put it onto the battlefield, then shuffle.")]
    [InlineData("You may search your library for a basic land card, put it onto the battlefield, then shuffle.")]
    [InlineData("Target player searches their library for a basic land card, puts it onto the battlefield, then shuffles.")]
    public void ANearMissIsNotRead(string line) =>
        Family.Read(Row("Zz Fixture", typeLine: "Sorcery", text: line), line).Should().BeNull();

    // The line is a spell's only on an instant or a sorcery with one face.
    [Theory]
    [InlineData("Artifact")]
    [InlineData("Creature — Elf")]
    [InlineData("Sorcery // Sorcery")]
    public void AnotherKindOfCardIsNotRead(string typeLine)
    {
        const string Line = "Search your library for a basic land card, put it onto the battlefield, then shuffle.";

        Family.Read(Row("Zz Fixture", typeLine: typeLine, text: Line), Line).Should().BeNull();
        Family.Read(Row("Zz Fixture", typeLine: "Instant", text: Line), Line).Should().NotBeNull();
    }

    [Theory]
    [InlineData("tapped;basic land")]
    [InlineData("sideways;basic land;it")]
    [InlineData("tapped;creature;it")]
    [InlineData("tapped;land|Forest;it")]
    [InlineData("tapped;basic land;them")]
    public void ParametersTheFamilyDoesNotReadStandForNothing(string parameters) =>
        Family.TryRender(new LineReading(Family.Name, parameters)).Should().BeNull();
}
