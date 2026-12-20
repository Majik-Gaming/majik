using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's writer")]
public sealed class GraveyardCreatureKeywordGrantWriterTests
{
    private const string Text = "As long as this card is in your graveyard and you control a Mountain, creatures you control have haste.";
    private static readonly GraveyardCreatureKeywordGrantFamily Family = new();

    [Fact]
    public void TheOwnedParagraphRoundTripsItsTypedLandAndKeyword()
    {
        var card = EmbeddedCardRepository.Shared.GetByName("Anger")!;
        var line = Assert.Single(PrintedLines.Of(card), printed => printed.Number == 2);
        Assert.Equal(Text, line.RecordText);
        var reading = Assert.IsType<LineReading>(Family.Read(card, line));
        Assert.Equal(Text, Family.TryRender(reading));
        Assert.Equal(reading, Family.Uncite(Family.Cite(reading), card));
        var frame = Assert.Single(Family.Define(reading)!.Value);
        Assert.Equal(new GraveyardCreatureKeywordGrantDef(CardSubtype.Mountain, "Haste"), frame);
        var generated = Assert.IsType<GeneratedCard>(DefinitionGenerator.Generate(card).Card);
        Assert.Contains("new GraveyardCreatureKeywordGrantDef(CardSubtype.Mountain, \"Haste\")", DefinitionSource.Write(generated));
    }

    [Theory]
    [InlineData("your graveyard", "exile")]
    [InlineData("your graveyard", "a graveyard")]
    [InlineData("a Mountain", "two Mountains")]
    [InlineData("a Mountain", "a basic Mountain")]
    [InlineData("creatures you control", "other creatures you control")]
    [InlineData("have haste.", "have haste until end of turn.")]
    public void ReplacingAnOwnedTermDoesNotClaimTheNewAbility(string from, string to)
    {
        var text = Text.Replace(from, to, StringComparison.Ordinal);
        Assert.Null(Family.Read(Row(text), text));
    }

    [Fact]
    public void AQuotedParagraphCannotSupplyTheGraveyardAbility()
    {
        var card = Row($"Enchanted creature has “Haste\n{Text}”");
        Assert.Null(Family.Read(card, Text));
    }

    private static CardEntity Row(string text) =>
        new() { Name = "Fixture", TypeLine = "Creature — Incarnation", OracleText = text };
}
