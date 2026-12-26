using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;
using Xunit;

namespace Majik.Core.Tests.CardText.Families;

public sealed class CreateTokensThatFightWriterTests
{
    private const string Text = "For each creature your opponents control, create a 4/4 green Phyrexian Beast creature token. "
        + "Each of those tokens fights a different one of those creatures.";

    [Fact]
    public void WritesOneOrdinaryTargetlessSpellWithTheExactGroupAndPrintedToken()
    {
        var card = Card(Text);
        var family = new CreateTokensThatFightFamily();
        var reading = Assert.IsType<LineReading>(family.Read(card, Text));
        Assert.Equal(Text, family.TryRender(reading));
        Assert.Equal(reading, family.Uncite(family.Cite(reading), card));
        var spell = Assert.IsType<SpellDef>(family.DefineSpell(reading));
        Assert.Empty(spell.Targets);
        Assert.Equal(new EffectDef.CreateTokensThatFight(
            new Affected.Each(Selector.Permanents(ObjectFilter.Is(CardType.Creature) & ObjectFilter.AnOpponentControls)),
            4, 4, ManaColor.Green, Seq.Of(CardSubtype.Phyrexian, CardSubtype.Beast)), spell.Effect);
        var writer = (IAbilitySourceWriter)family;
        Assert.Contains("Seq.Of(CardSubtype.Phyrexian, CardSubtype.Beast)", writer.TryWriteSpell(spell, card.Name)!.Value.Call);
        Assert.Null(writer.TryWriteSpell(new(default, ((EffectDef.CreateTokensThatFight)spell.Effect) with { Color = ManaColor.Red }), card.Name));
    }

    [Theory]
    [InlineData("your opponents control", "you control")]
    [InlineData("green", "red")]
    [InlineData("Phyrexian Beast", "Beast")]
    [InlineData("a different one", "one")]
    [InlineData("those tokens", "those creatures")]
    public void ChangedTokenGroupAndFightObligationsAreOutsideTheReading(string original, string replacement)
    {
        var mutated = Text.Replace(original, replacement, StringComparison.Ordinal);
        Assert.Null(new CreateTokensThatFightFamily().Read(Card(mutated), mutated));
    }

    [Theory]
    [InlineData("Choose one —\n• ", "\n• Draw a card.")]
    [InlineData("Create a token with “Haste.\n", "”")]
    [InlineData("Station\n6+ | ", "")]
    public void ScopedOccurrencesNeverBecomeWholeSpells(string prefix, string suffix)
    {
        var card = Card(prefix + Text + suffix);
        var family = new CreateTokensThatFightFamily();
        Assert.Null(family.Read(card, Text));
        Assert.DoesNotContain(PrintedLines.Of(card).Skip(1), line => family.Read(card, line) is not null);
    }

    private static CardEntity Card(string oracle) => new() { Name = "Fixture", TypeLine = "Sorcery", OracleText = oracle };
}
