using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's reader and writer")]
public sealed class LandSearchActivationFamilyWriterTests
{
    private static readonly LandSearchActivationFamily Family = new();

    [Theory]
    [InlineData("Fabled Passage", "untap;{T}+Sacrifice this land;basic land;it;4")]
    [InlineData("Sakura-Tribe Elder", "tapped;Sacrifice this creature;basic land;that card")]
    [InlineData("Wayfarer's Bauble", "tapped;{2}+{T}+Sacrifice this artifact;basic land;that card")]
    [InlineData("Mountain Valley", "battlefield;{T}+Sacrifice this land;Mountain|Forest;it")]
    [InlineData("Braidwood Sextant", "hand;{2}+{T}+Sacrifice this artifact;basic land;that card")]
    public void TheGeneratorWritesTheExactFrame(string name, string parameters)
    {
        var row = Pool(name);
        var line = PrintedLines.Of(row).Single(l => Family.Read(row, l.RecordText) is not null);
        var reading = Family.Read(row, line.RecordText)!;
        reading.Parameters.Should().Be(parameters);
        Family.TryRender(reading).Should().Be(line.RecordText);
        Family.Uncite(Family.Cite(reading), row).Should().Be(reading);

        var card = Written(row);
        var ability = Family.Define(reading)!.Value[0];
        card.Definition.Faces[0].Abilities.Should().Contain(ability);
        AbilitySource.PrintedLine(ability, out var labelOnly).Should().Be(line.Text);
        labelOnly.Should().BeFalse();
    }

    // Lines one word away from a read one: each is left for the step that builds it, or for no one.
    [Theory]
    [InlineData("{T}: Search your library for a creature card, put it onto the battlefield, then shuffle.")]
    [InlineData("{T}: Search your library for a basic land card, put it onto the battlefield, then shuffle. Draw a card.")]
    [InlineData("{T}: Search your library for up to two basic land cards with different names, put them onto the battlefield tapped, then shuffle.")]
    [InlineData("{T}: Search your library for a basic land card, put it into your graveyard, then shuffle.")]
    [InlineData("{T}: Search your library for a basic land card, put it onto the battlefield tapped.")]
    [InlineData("{T}: Search your library for a basic land card, put it into your hand, then shuffle.")]
    [InlineData("{T}: Search your library for a basic Wastes card, put it onto the battlefield, then shuffle.")]
    [InlineData("{T}: Search your library for a snow land card, put it onto the battlefield, then shuffle.")]
    [InlineData("{X}, {T}: Search your library for a basic land card, put it onto the battlefield, then shuffle.")]
    [InlineData("{T}: Search your library for a basic land card, put it onto the battlefield, then shuffle. Activate only as a sorcery.")]
    [InlineData("{T}: Target player searches their library for a basic land card, puts it onto the battlefield, then shuffles.")]
    public void ANearMissIsNotRead(string line) =>
        Family.Read(Row("Zz Fixture", typeLine: "Artifact", text: line), line).Should().BeNull();

    // The lines of the two older families stay theirs.
    [Theory]
    [InlineData("Evolving Wilds")]
    [InlineData("Polluted Delta")]
    public void AnOlderFamilysLineStaysItsOwn(string name)
    {
        var row = Pool(name);
        PrintedLines.Of(row).Should().OnlyContain(line => Family.Read(row, line.RecordText) == null);
    }
}
