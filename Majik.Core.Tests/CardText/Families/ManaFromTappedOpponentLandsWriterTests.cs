using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Xunit;
using static Majik.Core.Tests.CardText.WriterTestKit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of the whole-line reader and writer")]
public sealed class ManaFromTappedOpponentLandsWriterTests
{
    private const string Text = "Add {R} for each tapped land your opponents control.";
    private static readonly ManaFromTappedOpponentLandsFamily Family = new();

    [Fact]
    public void TheOwnedSpellRoundTripsThroughOneCountedManaInstruction()
    {
        var card = Pool("Mana Geyser");
        var line = Assert.Single(PrintedLines.Of(card), printed => printed.Number == 1);
        Assert.Equal(Text, line.Text);
        var reading = Assert.IsType<LineReading>(Family.Read(card, line));
        Assert.Equal(Text, Family.TryRender(reading));
        Assert.Equal(reading, Family.Uncite(Family.Cite(reading), card));
        var spell = Assert.IsType<SpellDef>(Family.DefineSpell(reading));
        Assert.Empty(spell.Targets);
        var tappedOpposingLands = Selector.Permanents(ObjectFilter.Is(CardType.Land)
            & ObjectFilter.Tapped & ObjectFilter.AnOpponentControls);
        Assert.Equal(new EffectDef.AddMana(ManaColor.Red, new QuantityDef.CountOf(new Affected.Each(tappedOpposingLands))),
            spell.Effect);
        Assert.Contains("new EffectDef.AddMana(ManaColor.Red, new QuantityDef.CountOf", FileOf(card));
    }

    [Theory]
    [InlineData("{R}", "{R}{R}")]
    [InlineData("tapped land", "untapped land")]
    [InlineData("tapped land", "tapped permanent")]
    [InlineData("your opponents control", "you control")]
    [InlineData("your opponents control", "an opponent controls")]
    [InlineData("control.", "control. Draw a card.")]
    public void ChangedInstructionsHaveNoClaim(string from, string to)
    {
        var text = Text.Replace(from, to, StringComparison.Ordinal);
        Assert.Null(Family.Read(Row("Zz Mana Fixture", "Sorcery", text), text));
    }

    [Fact]
    public void AQuotedParagraphAndADifferentManaInstructionHaveNoClaim()
    {
        var row = Row("Zz Mana Fixture", "Sorcery", $"Target creature gains “Flying\n{Text}”");
        Assert.Null(Family.Read(row, Text));
        var writer = (IAbilitySourceWriter)Family;
        Assert.Null(writer.TryWriteSpell(new SpellDef(default, new EffectDef.AddMana(ManaColor.Red, QuantityDef.Of(3))), row.Name));
    }
}
