using FluentAssertions;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's reader and writer")]
public sealed class ConditionalSelfStaticFamilyWriterTests
{
    private const string Name = "Goddric, Cloaked Reveler";
    private static readonly ConditionalSelfStaticFamily Family = new();

    private static readonly string Line = "Celebration — As long as two or more nonland permanents entered the battlefield under "
        + "your control this turn, Goddric is a Dragon with base power and toughness 4/4, flying, and \"{R}: Dragons you control "
        + "get +1/+0 until end of turn.\"";

    private const string Loses = " (He loses all other creature types.)";

    private static Majik.Core.CardData.CardEntity Row(string text) =>
        WriterTestKit.Row(Name, typeLine: "Legendary Creature — Human Noble", text: text);

    [Fact]
    public void TheCardsLineRoundTripsAndIsWritten()
    {
        var card = Pool(Name);
        var line = Assert.Single(PrintedLines.Of(card), line => line.Number == 2);
        line.Text.Should().Be(Line);
        var reading = Family.Read(card, line)!;
        Family.TryRender(reading).Should().Be(Line);
        Family.Uncite(Family.Cite(reading), card).Should().Be(reading);
        ConditionalSelfStaticFamily.PartitionOf(reading).Should().Be(ConditionalSelfStaticFamily.Animation);
        var written = DefinitionSource.Write(Written(card));
        written.Should().Contain("new LayerPart.Type(TypeChange.Remove(subtypes: CreatureTypes.AllSubtypes))")
            .And.Contain("new LayerPart.Type(TypeChange.Add(subtypes: [CardSubtype.Dragon]))")
            .And.Contain("new LayerPart.PtSet(PtFormula.Of(4, 4))")
            .And.Contain("new ActivatedAbilityDef(Seq.Of<CostDef>(new CostDef.Mana(\"{R}\"))")
            .And.NotContain(Line);
    }

    [Theory]
    [InlineData("a Dragon", "a Forest")]
    [InlineData("4/4", "4/x")]
    [InlineData("flying, and", "flying. It has")]
    [InlineData("until end of turn.", "until your next turn.")]
    [InlineData("{R}:", "{R}, {T}:")]
    [InlineData("Dragons you control get +1/+0", "Draw a card")]
    [InlineData("Dragons you control get", "This token gets")]
    [InlineData("Dragons you control get", "This creature gets")]
    [InlineData("Dragons you control get", "Target creature gets")]
    public void AChangedAnimationIsNotRead(string from, string to)
    {
        var card = Row("Haste\n" + Line.Replace(from, to, StringComparison.Ordinal) + Loses);
        PrintedLines.Of(card).Where(line => line.Number == 2).Should().OnlyContain(line => Family.Read(card, line) == null);
    }

    // The colour is a value object: the file that names it must import its namespace.
    [Fact]
    public void AColourConditionImportsTheNamespaceOfTheColour()
    {
        var written = DefinitionSource.Write(Written(Pool("Ember Weaver")));
        written.Should().Contain("ManaColor.Red").And.Contain("using Majik.Core.ValueObjects;");
    }

    [Fact]
    public void AnAnimationThatDoesNotSayItLosesOtherTypesIsNotRead()
    {
        var card = Row("Haste\n" + Line);
        PrintedLines.Of(card).Where(line => line.Number == 2).Should().OnlyContain(line => Family.Read(card, line) == null);
    }
}
