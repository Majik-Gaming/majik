using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Tests.CardData;

public sealed class QualifiedEntryCopyReaderTests
{
    private const string Text = "You may have this creature enter as a copy of a creature you control with power 4 or greater, "
        + "except it's a Dragon in addition to its other types and it has flying.";

    [Fact]
    public void TheEntryCopyReaderKeepsTheQualifiedSourceAndBothExceptions()
    {
        var reading = EntersAsCopyBinder.Read(Text, "Fixture Source");
        Assert.NotNull(reading);
        var line = Assert.IsType<EntersAsCopy>(reading.Line);
        Assert.Empty(reading.Unread);
        Assert.Equal(ZoneType.Battlefield, line.Sources.Zone);
        Assert.Equal(CopyFrom.You, line.Sources.From);
        Assert.Equal(4, line.Sources.MinimumPower);
        Assert.Equal(new CopyKind(CardType.Creature), Assert.Single(line.Sources.AnyOf));
        Assert.Equal(new[] { CardSubtype.Dragon }, line.Except.AddSubtypes);
        Assert.Equal(new[] { "Flying" }, line.Except.AddKeywords);
    }

    [Theory]
    [InlineData("a creature an opponent controls with power 4 or greater")]
    [InlineData("a creature card in your graveyard with power 4 or greater")]
    [InlineData("a creature you control with power 4 or less")]
    [InlineData("a creature you control with power 4000000000 or greater")]
    public void UnreadQualificationsNeverBroadenTheSources(string source)
    {
        var text = Text.Replace("a creature you control with power 4 or greater", source);
        Assert.Null(EntersAsCopyBinder.Read(text, "Fixture Source")!.Line);
    }

    [Theory]
    [InlineData("Flying\n", "")]
    [InlineData("Whenever this creature attacks, it gains the following ability.\n\"Flying.\n", "\"")]
    [InlineData("Station (Tap another creature you control.)\n8+ | This creature has vigilance.\n", "")]
    [InlineData("Choose one —\n• ", "\n• Draw a card.")]
    public void OnlyAnOrdinaryPrintedParagraphDefinesTheCopy(string prefix, string suffix)
    {
        var family = new QualifiedCreatureEntryCopyFamily();
        var card = new CardEntity { Name = "Fixture Source", TypeLine = "Creature — Dragon", OracleText = $"{prefix}{Text}{suffix}" };
        var reading = family.Read(card, Text);

        if (prefix != "Flying\n")
        {
            Assert.Null(reading);
            return;
        }

        Assert.NotNull(reading);
        Assert.Equal(Text, family.TryRender(reading));
        var definition = new QualifiedCreatureEntryCopyDef(card.Name, 4, CardSubtype.Dragon, new AbilityDef.Keyword("Flying"));
        Assert.Equal(definition, Assert.Single(family.Define(reading)!));
        Assert.Equal(definition, Assert.Single(family.Define(family.Uncite(family.Cite(reading), card)!)!));
    }
}
