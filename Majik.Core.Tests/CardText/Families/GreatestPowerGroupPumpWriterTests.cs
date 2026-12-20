using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

public sealed class GreatestPowerGroupPumpWriterTests
{
    private const string Text = "Until end of turn, creatures you control gain trample and get +X/+X, "
        + "where X is the greatest power among creatures you control.";

    [Fact]
    public void AnOrdinarySpellWritesOneValueAndOneSharedRecipientGroup()
    {
        var family = new GreatestPowerGroupPumpFamily();
        var card = Host(Text);
        var reading = family.Read(card, Text);
        Assert.NotNull(reading);
        Assert.Equal(Text, family.TryRender(reading));
        Assert.Equal(reading, family.Uncite(family.Cite(reading), card));

        var frame = family.DefineSpell(reading);
        Assert.NotNull(frame);
        Assert.Empty(frame.Targets);
        var effect = Assert.IsType<EffectDef.WhereX>(frame.Effect);
        var amount = Assert.IsType<QuantityDef.InView>(effect.Amount);
        var recipients = new Affected.Each(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.YouControl));
        Assert.Equal(Quantity.GreatestPower(recipients.Filter), amount.Expression);
        Assert.Equal(
            new EffectDef.Sequence(Seq.Of(
                EffectDef.Grant(recipients, "Trample"),
                EffectDef.Pump(recipients, QuantityDef.AnnouncedX, QuantityDef.AnnouncedX))),
            effect.Then);
        Assert.False(effect.ReadsAnnouncedX);
    }

    [Theory]
    [InlineData("Choose one —\n• ", "\n• Draw a card.")]
    [InlineData("When this enters, it gains “Flying.\n", "”")]
    [InlineData("8+ | ", "")]
    [InlineData("", "\nDraw a card.")]
    [InlineData("", " Activate only as a sorcery.")]
    public void ADetachedOrIncompleteSpellParagraphIsRefused(string prefix, string suffix) =>
        Assert.Null(new GreatestPowerGroupPumpFamily().Read(Host(prefix + Text + suffix), Text));

    [Theory]
    [InlineData("greatest power", "greatest toughness")]
    [InlineData("among creatures you control", "among creatures on the battlefield")]
    [InlineData("gain trample", "gain flying")]
    [InlineData("+X/+X", "+X/+0")]
    public void AnotherGroupQuantityOrInstructionIsOutsideTheReading(string printed, string changed)
    {
        var text = Text.Replace(printed, changed, StringComparison.Ordinal);
        Assert.Null(new GreatestPowerGroupPumpFamily().Read(Host(text), text));
    }

    private static CardEntity Host(string text) => new()
    {
        Name = "Fixture Spell",
        TypeLine = "Sorcery",
        ManaCost = "{3}{G}{G}",
        OracleText = text,
    };
}
