using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.Zones;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's builder")]
public sealed class PaidGraveyardReturnTriggerWriterTests
{
    private const string Text = "Whenever a Dragon you control enters, you may pay {R}. If you do, return this card from your graveyard to your hand.";
    private static readonly PaidGraveyardReturnTriggerFamily Family = new();

    [Fact]
    public void TheFrameReadsPrintsAndWritesTheExactActiveZoneAndTheCost()
    {
        var card = Card(Text);
        var reading = Assert.IsType<LineReading>(Family.Read(card, Text));
        Assert.Equal(Text, Family.TryRender(reading));
        Assert.Equal(reading, Family.Uncite(Family.Cite(reading), card));
        var frame = Assert.IsType<TriggeredAbilityDef>(Assert.Single(Family.Define(reading)!.Value));
        Assert.Equal(ZoneType.Graveyard, frame.FunctionsIn);
        Assert.Equal(new TriggerDef.ObjectEnters(TriggerPlayer.You, ObjectFilter.Is(CardSubtype.Dragon)), frame.When);
        Assert.Equal(new EffectDef.PayToReturnSelfFromGraveyard(new CostDef.Mana("{R}")), frame.Effect);
        Assert.False(frame.Optional);
        Assert.Null(frame.If);
        Assert.Empty(frame.Targets);

        var writer = (IAbilitySourceWriter)Family;
        Assert.Equal(Text, writer.TryPrintAbility(frame));
        Assert.Contains("FunctionsIn = ZoneType.Graveyard", writer.TryWriteAbility(frame, card.Name)!.Value.Call);
        Assert.Null(writer.TryWriteAbility(frame with { FunctionsIn = ZoneType.Battlefield }, card.Name));
        Assert.Null(writer.TryWriteAbility(frame with { Optional = true }, card.Name));
    }

    [Theory]
    [InlineData("Choose one —\n• " + Text + "\n• Draw a card.")]
    [InlineData("That creature has “" + Text + "”")]
    [InlineData("Station\n8+ | " + Text)]
    [InlineData(Text + " Draw a card.")]
    [InlineData("Whenever a Dragon enters, you may pay {R}. If you do, return this card from your graveyard to your hand.")]
    [InlineData("Whenever a Dragon you control enters, you may pay {X}. If you do, return this card from your graveyard to your hand.")]
    [InlineData("Whenever a Dragon you control enters, you may pay {R}. If you do, return target card from your graveyard to your hand.")]
    public void NonordinaryAndDifferentWordingDoesNotBind(string text)
    {
        var card = Card(text);
        Assert.Null(Family.Read(card, Text));
        foreach (var line in PrintedLines.Of(card).Skip(1))
            Assert.Null(Family.Read(card, line.RecordText));
    }

    private static CardEntity Card(string text) => new() { Name = "Fixture", TypeLine = "Instant", OracleText = text };
}
