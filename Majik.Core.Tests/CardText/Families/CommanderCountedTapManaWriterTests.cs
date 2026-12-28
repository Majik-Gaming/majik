using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of the commander maximum mana reader and writer")]
public sealed class CommanderCountedTapManaWriterTests
{
    private const string Words = "the greatest mana value among commanders you control";
    private const string Head = "{T}: Add X mana of any one color, where X is ";
    private const string Line = Head + Words + ".";

    [Fact]
    public void TheLineRoundTripsWithAControlledBattlefieldSelectorOnAnArbitraryName()
    {
        var row = Row("Zz Fixture Seat", "Artifact",
            "This artifact enters tapped.\n{T}: Add three mana of any one color.\n" + Line,
            cost: "{6}", power: null, toughness: null);
        var reader = new TapForManaFamily();
        var reading = Assert.IsType<LineReading>(reader.Read(row, Line));
        reader.TryRender(reading).Should().Be(Line);
        reader.Uncite(reader.Cite(reading)).Should().Be(reading);

        var quantity = new QuantityDef.InView(Quantity.GreatestManaValue(
            Selector.Permanents(new ObjectFilter.IsCommander() & ObjectFilter.YouControl)));
        var grammar = Grammar.Engine.Start();
        grammar.Read<QuantityDef>(NodeKind.Quantity, new Phrase(Words)).Should().Be(quantity);
        var card = Written(row);
        card.Definition.Faces[0].Abilities.Should().Equal(new EntersTappedDef(),
            new TapManaDef(Seq.Of("{W}{W}{W}", "{U}{U}{U}", "{B}{B}{B}", "{R}{R}{R}", "{G}{G}{G}")),
            new TapManaDef(default, Counted: new(quantity)));
        DefinitionSource.Write(card).Should().Contain("Quantity.GreatestManaValue(Selector.Permanents(")
            .And.Contain("new ObjectFilter.IsCommander() & ObjectFilter.YouControl");
    }

    [Theory]
    [InlineData("{T}: Add X mana of any one color, where X is the greatest mana value among commanders you own.")]
    [InlineData("{T}: Add X mana of any one color, where X is the greatest mana value among permanents you control.")]
    [InlineData("{T}: Add X mana of any one color, where X is the number of commanders you control.")]
    [InlineData("{T}: Add X mana of any one color, where X is the number of opponents you attacked this turn.")]
    [InlineData("{T}: Add X mana in any combination of colors, where X is " + Words + ".")]
    [InlineData("{T}, Sacrifice this artifact: Add X mana of any one color, where X is " + Words + ".")]
    [InlineData(Line + " Draw a card.")]
    public void RelatedLinesNeedTheirOwnSupportedQuantityCostOrOutput(string words) =>
        new TapForManaFamily().Read(null, words).Should().BeNull();
}
