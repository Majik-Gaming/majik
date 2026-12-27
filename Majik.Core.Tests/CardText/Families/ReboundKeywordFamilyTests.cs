using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Layers;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

public sealed class ReboundKeywordFamilyTests
{
    private static readonly ReboundKeywordFamily Family = new();

    [Theory]
    [InlineData("Instant", "Rebound")]
    [InlineData("Sorcery", "Rebound (You may cast this card again at your next upkeep.)")]
    public void TheWholePrintedKeywordRoundTrips(string type, string line)
    {
        var card = Card(type, line);

        var reading = Assert.IsType<LineReading>(Family.Read(card, line));
        Assert.Equal("Rebound", Family.TryRender(reading));
        Assert.Equal(reading, Family.Uncite(Family.Cite(reading), card));
        Assert.Equal(new AbilityDef.Keyword("Rebound"), Assert.Single(Family.Define(reading)!.Value));
    }

    [Theory]
    [InlineData("Instant", "This spell gains rebound.")]
    [InlineData("Instant", "Rebound and draw a card.")]
    [InlineData("Instant", "Rebound — Pay 1 life.")]
    [InlineData("Instant", "Rebound, cascade")]
    [InlineData("Instant", "Rebound (Reminder.) Draw a card.")]
    [InlineData("Enchantment", "Rebound")]
    public void AGrantOrAnIncompleteReadIsRefused(string type, string line) =>
        Assert.Null(Family.Read(Card(type, line), line));

    private static CardEntity Card(string type, string line) =>
        new() { Name = "Fixture", TypeLine = type, Layout = "normal", ManaCost = "{U}", OracleText = line };
}
