using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of the counted tap mana reader and writer")]
public sealed class CountedTapManaWriterTests
{
    internal const string Body = "{T}: Choose a color. Add an amount of mana of that color equal to the number of opponents you attacked this turn.";
    private const string Fixed = "{T}: Add one mana of any color.";

    [Theory]
    [InlineData("")]
    [InlineData("Battlefront — ")]
    public void TheWholeLineRoundTripsAndWritesTheExistingCountedFrame(string prefix)
    {
        var text = prefix + Body;
        var row = Row("Zz Fixture Beacon", "Legendary Artifact", Fixed + "\n" + text,
            cost: "{2}{R}", power: null, toughness: null);
        var family = new TapForManaFamily();
        var reading = Assert.IsType<LineReading>(family.Read(row, text));
        family.TryRender(reading).Should().Be(text);
        family.Uncite(family.Cite(reading)).Should().Be(reading);

        var card = Written(row);
        card.Definition.Faces[0].Abilities.Should().Equal(
            new TapManaDef(Seq.Of("{W}", "{U}", "{B}", "{R}", "{G}")),
            new TapManaDef(default, Counted: new(new QuantityDef.OpponentsAttackedThisTurn())));
        DefinitionSource.Write(card).Should().Contain(
            "WithAbility(new TapManaDef(default, Counted: new(new QuantityDef.OpponentsAttackedThisTurn())))");
    }

    [Theory]
    [InlineData("Exhaust — ", "opponents you attacked this turn")]
    [InlineData("", "creatures you control")]
    [InlineData("", "opponents you attacked this combat")]
    public void AKeywordOrUnsupportedQuantityIsRefused(string prefix, string noun)
    {
        var text = prefix + Body.Replace("opponents you attacked this turn", noun, StringComparison.Ordinal);
        new TapForManaFamily().Read(null, text).Should().BeNull();
    }
}
