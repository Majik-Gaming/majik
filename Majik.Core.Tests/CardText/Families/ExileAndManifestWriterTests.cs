using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

[Trait("NotAGuard", "unit tests of one family's builder")]
public sealed class ExileAndManifestWriterTests
{
    private const string Text = "Exile target creature. Its controller manifests the top card of their library.";
    private static readonly ExileAndManifestFamily Family = new();

    [Fact]
    public void TheOwnedParagraphComposesAnExileAndAControllerRider()
    {
        var card = Card(Text);
        var reading = Assert.IsType<LineReading>(Family.Read(card, Text));
        Assert.Equal(Text, Family.TryRender(reading));
        Assert.Equal(reading, Family.Uncite(Family.Cite(reading), card));
        var spell = Assert.IsType<SpellDef>(Family.DefineSpell(reading));
        Assert.Equal(TargetSpec.CreaturePermanent, Assert.Single(spell.Targets));
        var rider = Assert.IsType<EffectDef.ThenForTargetController>(spell.Effect);
        Assert.Equal(0, rider.Slot);
        Assert.Equal(new EffectDef.Exile(new Affected.Target(0)), rider.First);
        Assert.IsType<EffectDef.ManifestTop>(rider.Rider);
        var source = ((IAbilitySourceWriter)Family).TryWriteSpell(spell, card.Name);
        Assert.Contains("new EffectDef.ManifestTop()", source!.Value.Call);
    }

    [Theory]
    [InlineData("Exile target creature. Its owner manifests the top card of their library.")]
    [InlineData("Exile target creature. Its controller may manifest the top card of their library.")]
    [InlineData("Exile target land. Its controller manifests the top card of their library.")]
    [InlineData(Text + " Draw a card.")]
    [InlineData(Text + "\nDraw a card.")]
    [InlineData("That creature has “" + Text + "”")]
    [InlineData("Choose one —\n• " + Text + "\n• Draw a card.")]
    public void AChangedOrScopedParagraphDoesNotRead(string oracle)
    {
        var card = Card(oracle);
        Assert.Null(Family.Read(card, Text));
        foreach (var line in PrintedLines.Of(card).Skip(1))
            Assert.Null(Family.Read(card, line.RecordText));
    }

    private static CardEntity Card(string text) => new() { Name = "Fixture", TypeLine = "Instant", OracleText = text };
}
